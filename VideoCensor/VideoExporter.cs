using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using OpenCvSharp;
using System.Text.RegularExpressions;

namespace VideoCensor
{
    public enum ExportQuality { High, Medium, Small }
    public enum ExportFormat { Mp4, WebM, Gif }

    public class ExportOptions
    {
        public string VideoPath;
        public string OutputPath;
        public ExportQuality Quality = ExportQuality.Medium;
        public List<Tracker> Trackers;
        public ExportFormat Format = ExportFormat.Mp4;
    }

    public class ExportResult
    {
        public bool Success;
        public bool Cancelled;
        public string Message;
        public long FramesWritten;
    }

    public static class VideoExporter
    {
        public static string FindFfmpeg()
        {
            string local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
            if (File.Exists(local))
                return local;

            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(Path.PathSeparator))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim().Trim('"'), "ffmpeg.exe");
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch { }
            }

            return null;
        }

        // name_vcexport.mp4 first, then name_vcexport(1).mp4, (2), ...
        // The number is always highest-existing + 1, so it counts how many exports there have been.
        public static string Extension(ExportFormat f)
        {
            switch (f)
            {
                case ExportFormat.WebM: return ".webm";
                case ExportFormat.Gif: return ".gif";
                default: return ".mp4";
            }
        }

        // name_vcexport.ext first, then (1), (2) ... counted across all formats
        public static string NextExportPath(string videoPath, ExportFormat format)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(videoPath));
            string name = Path.GetFileNameWithoutExtension(videoPath);

            var rx = new Regex(
                "^" + Regex.Escape(name) + @"_vcexport(?:\(?(\d+)\)?)?\.(?:mp4|webm|gif)(?:\.part)?$",
                RegexOptions.IgnoreCase);

            int highest = -1;

            foreach (string file in Directory.GetFiles(dir, name + "_vcexport*"))
            {
                Match m = rx.Match(Path.GetFileName(file));
                if (!m.Success) continue;

                int n = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;
                highest = Math.Max(highest, n);
            }

            string ext = Extension(format);

            return highest < 0
                ? Path.Combine(dir, name + "_vcexport" + ext)
                : Path.Combine(dir, name + "_vcexport(" + (highest + 1) + ")" + ext);
        }

        private static int VpxCrf(ExportQuality q)
        {
            switch (q)
            {
                case ExportQuality.High: return 20;
                case ExportQuality.Small: return 38;
                default: return 31;
            }
        }

        private static int Crf(ExportQuality q)
        {
            switch (q)
            {
                case ExportQuality.High: return 12;
                case ExportQuality.Small: return 28;
                default: return 23;
            }
        }

        private static string Preset(ExportQuality q)
        {
            // Slower presets compress better at the same CRF, so High keeps more detail per bit
            return q == ExportQuality.High ? "slow" : "medium";
        }

        public static ExportResult Run(
            ExportOptions o, string ffmpegPath,
            CancellationToken token, IProgress<long> progress)
        {
            string temp = o.OutputPath + ".part";
            Process proc = null;
            bool success = false;

            try
            {
                using (var cap = new VideoCapture(o.VideoPath, VideoCaptureAPIs.FFMPEG))
                using (var frame = new Mat())
                {
                    if (!cap.IsOpened())
                        return Fail("Could not open the video.");

                    double fps = cap.Get(VideoCaptureProperties.Fps);
                    if (fps <= 0 || double.IsNaN(fps)) fps = 30;

                    if (!cap.Read(frame) || frame.Empty())
                        return Fail("The video has no readable frames.");

                    int w = frame.Width, h = frame.Height;

                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };

                    foreach (string a in BuildArgs(o, w, h, fps, temp))
                        psi.ArgumentList.Add(a);

                    var errors = new StringBuilder();
                    proc = new Process { StartInfo = psi };
                    proc.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                            lock (errors) errors.AppendLine(e.Data);
                    };

                    proc.Start();
                    proc.BeginErrorReadLine();

                    var buffer = new byte[w * h * 3];
                    Stream stdin = proc.StandardInput.BaseStream;
                    long index = 0;
                    bool pipeBroken = false;

                    do
                    {
                        if (token.IsCancellationRequested)
                        {
                            KillQuietly(proc);
                            return new ExportResult { Cancelled = true, Message = "Cancelled." };
                        }

                        if (frame.Width != w || frame.Height != h ||
                            frame.Type() != MatType.CV_8UC3)
                        {
                            KillQuietly(proc);
                            return Fail("The video changes size or format part way through, " +
                                        "which isn't supported.");
                        }

                        EffectRenderer.ApplyTrackers(frame, o.Trackers, index);
                        CopyToBuffer(frame, buffer);

                        try { stdin.Write(buffer, 0, buffer.Length); }
                        catch (IOException) { pipeBroken = true; break; }

                        index++;
                        if (index % 4 == 0)
                            progress.Report(index);
                    }
                    while (cap.Read(frame) && !frame.Empty());

                    try { stdin.Close(); } catch (IOException) { }
                    proc.WaitForExit();      // also waits for the stderr reader to finish

                    if (pipeBroken || proc.ExitCode != 0)
                    {
                        string text;
                        lock (errors) text = errors.ToString().Trim();
                        if (text.Length > 600) text = text.Substring(text.Length - 600);
                        return Fail("ffmpeg failed.\n\n" + text);
                    }

                    File.Move(temp, o.OutputPath, true);
                    success = true;
                    progress.Report(index);

                    return new ExportResult { Success = true, FramesWritten = index };
                }
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
            finally
            {
                if (proc != null)
                {
                    KillQuietly(proc);
                    proc.Dispose();
                }

                if (!success)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
            }
        }

        private static ExportResult Fail(string message)
        {
            return new ExportResult { Message = message };
        }

        private static void KillQuietly(Process p)
        {
            try
            {
                if (!p.HasExited)
                {
                    p.Kill(true);
                    p.WaitForExit(3000);
                }
            }
            catch { }
        }

        private static void CopyToBuffer(Mat m, byte[] buffer)
        {
            if (m.IsContinuous())
            {
                Marshal.Copy(m.Data, buffer, 0, buffer.Length);
                return;
            }

            int row = m.Width * 3;
            long step = m.Step();
            for (int y = 0; y < m.Height; y++)
                Marshal.Copy(IntPtr.Add(m.Data, (int)(y * step)), buffer, y * row, row);
        }

        private static List<string> BuildArgs(ExportOptions o, int w, int h, double fps, string temp)
        {
            var inv = CultureInfo.InvariantCulture;
            string fpsText = fps.ToString("0.#########", inv);

            var a = new List<string>
    {
        "-hide_banner", "-loglevel", "error", "-y",
        "-f", "rawvideo", "-pix_fmt", "bgr24",
        "-s", w + "x" + h, "-r", fpsText, "-i", "-"
    };

            if (o.Format == ExportFormat.Gif)
            {
                // Same size and frame rate as the source: no scale or fps filter, ever.
                // Each frame gets its own palette, so nothing is held in memory.
                string chain;

                switch (o.Quality)
                {
                    case ExportQuality.High:
                        chain = "split[a][b];[a]palettegen=stats_mode=single[p];" +
                                "[b][p]paletteuse=new=1:dither=sierra2_4a";
                        break;
                    case ExportQuality.Small:
                        chain = "split[a][b];[a]palettegen=max_colors=64:stats_mode=single[p];" +
                                "[b][p]paletteuse=new=1:dither=bayer:bayer_scale=5";
                        break;
                    default:
                        chain = "split[a][b];[a]palettegen=stats_mode=single[p];" +
                                "[b][p]paletteuse=new=1:dither=bayer:bayer_scale=3";
                        break;
                }

                a.AddRange(new[] { "-vf", chain, "-an", "-loop", "0", "-f", "gif", temp });
                return a;
            }

            a.AddRange(new[]
            {
        "-i", o.VideoPath,
        "-map", "0:v:0", "-map", "1:a:0?",
        "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2"
    });

            if (o.Format == ExportFormat.WebM)
            {
                a.AddRange(new[]
                {
            "-c:v", "libvpx-vp9", "-crf", VpxCrf(o.Quality).ToString(inv), "-b:v", "0",
            "-row-mt", "1", "-deadline", "good", "-cpu-used", "2",
            "-pix_fmt", "yuv420p",
            "-c:a", "libopus", "-b:a", "160k",
            "-shortest", "-f", "webm", temp
        });
            }
            else
            {
                a.AddRange(new[]
                {
            "-c:v", "libx264", "-preset", Preset(o.Quality),
            "-crf", Crf(o.Quality).ToString(inv),
            "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "192k",
            "-shortest", "-movflags", "+faststart",
            "-f", "mp4", temp
        });
            }

            return a;
        }


    }
}