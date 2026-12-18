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

    public class ExportOptions
    {
        public string VideoPath;
        public string OutputPath;
        public ExportQuality Quality = ExportQuality.Medium;
        public List<Tracker> Trackers;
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
        public static string NextExportPath(string videoPath)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(videoPath));
            string name = Path.GetFileNameWithoutExtension(videoPath);

            // Also accepts the earlier un-bracketed form (name_vcexport1.mp4), so those files count too
            var rx = new Regex(
                "^" + Regex.Escape(name) + @"_vcexport(?:\(?(\d+)\)?)?\.mp4(?:\.part)?$",
                RegexOptions.IgnoreCase);

            int highest = -1;     // -1 = none exist, 0 = only the plain name exists

            foreach (string file in Directory.GetFiles(dir, name + "_vcexport*"))
            {
                Match m = rx.Match(Path.GetFileName(file));
                if (!m.Success) continue;

                int n = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;
                highest = Math.Max(highest, n);
            }

            return highest < 0
                ? Path.Combine(dir, name + "_vcexport.mp4")
                : Path.Combine(dir, name + "_vcexport(" + (highest + 1) + ").mp4");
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

                    string fpsText = fps.ToString("0.#########", CultureInfo.InvariantCulture);

                    foreach (string a in new[]
                    {
                        "-hide_banner", "-loglevel", "error", "-y",
                        "-f", "rawvideo", "-pix_fmt", "bgr24",
                        "-s", w + "x" + h, "-r", fpsText, "-i", "-",
                        "-i", o.VideoPath,
                        "-map", "0:v:0", "-map", "1:a:0?",
                        "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2",
                        "-c:v", "libx264", "-preset", Preset(o.Quality),
                        "-crf", Crf(o.Quality).ToString(CultureInfo.InvariantCulture),
                        "-pix_fmt", "yuv420p",
                        "-c:a", "aac", "-b:a", "192k",
                        "-shortest", "-movflags", "+faststart",
                        "-f", "mp4", temp
                    })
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
    }
}