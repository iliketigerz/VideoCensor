using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenCvSharp;
using System.Diagnostics;

namespace VideoCensor
{
    public enum TrackStopReason
    {
        Lost, ReachedKeyframe, ReachedStopFrame, ReachedEnd, Cancelled, Error
    }

    public class TrackProgress
    {
        public long Frame { get; set; }
        public TrackerRegion Region { get; set; }
        public byte[] PreviewJpeg { get; set; }
    }

    public class TrackResult
    {
        public TrackStopReason Reason { get; set; }
        public long LastGoodFrame { get; set; }
        public long EventFrame { get; set; }     // frame where it was lost / stopped
        public string Message { get; set; }

    }

    public static class RegionTracker
    {
        // Tuning constants
        private const int MaxCorners = 150;
        private const int MinPoints = 4;
        private const double MinInlierRatio = 0.25;
        private const double MaxForwardBackwardError = 2.0;
        private const int MaxMissedFrames = 5;
        private const double MinScaleStep = 0.95, MaxScaleStep = 1.05;
        private const double MaxRotationStepDegrees = 8;
        private const int BackwardChunkSize = 48;

        public static TrackResult Run(
    string videoPath,
    TrackerRegion startRegion,
    long startFrame,
    int direction,
    long? stopFrame,
    HashSet<long> keyframes,
    bool trackRotation,
    bool trackScale,
    long totalFrames,
    CancellationToken token,
    IProgress<TrackProgress> progress)
        {
            using (var cap = new VideoCapture(videoPath, VideoCaptureAPIs.FFMPEG))
            {
                if (!cap.IsOpened())
                    return new TrackResult
                    {
                        Reason = TrackStopReason.Error,
                        Message = "Could not open video for tracking.",
                        LastGoodFrame = startFrame,
                        EventFrame = startFrame
                    };

                TrackerRegion region = startRegion;
                long lastGood = startFrame;
                Mat prev = null;
                Mat anchor = null;
                var missed = new List<long>();
                var previewClock = Stopwatch.StartNew();
                long lastPreviewMs = -1000;

                try
                {
                    foreach (var item in ReadGray(cap, startFrame, direction, totalFrames))
                    {
                        long f = item.Key;
                        Mat curr = item.Value;

                        if (prev == null)           // the starting frame itself
                        {
                            if (!trackRotation && !trackScale)
                                anchor = MakeAnchor(curr, region);
                            prev = curr;
                            continue;
                        }

                        if (token.IsCancellationRequested)
                        {
                            curr.Dispose();
                            return Result(TrackStopReason.Cancelled, lastGood, f);
                        }

                        if (keyframes.Contains(f))
                        {
                            curr.Dispose();
                            return Result(TrackStopReason.ReachedKeyframe, lastGood, f);
                        }

                        TrackerRegion trial = region;

                        if (TryStep(prev, curr, ref trial, trackRotation, trackScale))
                        {
                            if (anchor != null) RefineWithAnchor(curr, anchor, ref trial);
                            // Recovered: frames we skipped hold the old region
                            foreach (long m in missed)
                                progress.Report(new TrackProgress { Frame = m, Region = region });
                            missed.Clear();

                            region = trial;
                            byte[] jpeg = null;
                            if (previewClock.ElapsedMilliseconds - lastPreviewMs >= 80)
                            {
                                jpeg = MakePreview(curr);
                                lastPreviewMs = previewClock.ElapsedMilliseconds;
                            }

                            progress.Report(new TrackProgress { Frame = f, Region = region, PreviewJpeg = jpeg });
                            lastGood = f;

                            prev.Dispose();
                            prev = curr;
                        }
                        else
                        {
                            // Keep 'prev' (the last good frame) and try the next frame against it
                            curr.Dispose();
                            missed.Add(f);

                            if (missed.Count > MaxMissedFrames)
                                return Result(TrackStopReason.Lost, lastGood, missed[0]);
                        }

                        if (stopFrame.HasValue && f == stopFrame.Value)
                            return Result(TrackStopReason.ReachedStopFrame, lastGood, f);
                    }

                    if (missed.Count > 0)
                        return Result(TrackStopReason.Lost, lastGood, missed[0]);

                    return Result(TrackStopReason.ReachedEnd, lastGood, lastGood);
                }
                finally
                {
                    if (prev != null) prev.Dispose();
                    if (anchor != null) anchor.Dispose();
                }
            }
        }

        private static TrackResult Result(TrackStopReason reason, long lastGood, long eventFrame)
        {
            return new TrackResult
            {
                Reason = reason,
                LastGoodFrame = lastGood,
                EventFrame = eventFrame
            };
        }

        // Yields grayscale frames starting at 'start', in the direction of travel.
        // The caller owns (and disposes) each Mat.
        private static IEnumerable<KeyValuePair<long, Mat>> ReadGray(
            VideoCapture cap, long start, int direction, long total)
        {
            if (direction > 0)
            {
                cap.Set(VideoCaptureProperties.PosFrames, start);

                for (long f = start; f < total; f++)
                {
                    using (var bgr = new Mat())
                    {
                        if (!cap.Read(bgr) || bgr.Empty())
                            yield break;

                        var gray = new Mat();
                        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
                        yield return new KeyValuePair<long, Mat>(f, gray);
                    }
                }
            }
            else
            {
                long chunkEnd = start;

                while (chunkEnd >= 0)
                {
                    long chunkStart = Math.Max(0, chunkEnd - BackwardChunkSize + 1);
                    var frames = new List<Mat>();

                    cap.Set(VideoCaptureProperties.PosFrames, chunkStart);

                    for (long f = chunkStart; f <= chunkEnd; f++)
                    {
                        using (var bgr = new Mat())
                        {
                            if (!cap.Read(bgr) || bgr.Empty())
                                break;

                            var gray = new Mat();
                            Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
                            frames.Add(gray);
                        }
                    }

                    if (frames.Count == 0)
                        yield break;

                    for (int i = frames.Count - 1; i >= 0; i--)
                        yield return new KeyValuePair<long, Mat>(chunkStart + i, frames[i]);

                    chunkEnd = chunkStart - 1;
                }
            }
        }

        private static byte[] MakePreview(Mat gray)
        {
            double scale = Math.Min(1.0, 640.0 / gray.Width);

            using (var small = new Mat())
            {
                Cv2.Resize(gray, small, new OpenCvSharp.Size(), scale, scale, InterpolationFlags.Area);
                return small.ToBytes(".jpg");
            }
        }

        // Moves 'region' from the 'prev' frame to the 'curr' frame.
        // Returns false if the target can't be followed reliably.
        private static bool TryStep(Mat prev, Mat curr, ref TrackerRegion region,
     bool trackRotation, bool trackScale)
        {
            // 1. Find features inside the (possibly rotated) region
            Point2f[] pts;
            using (var mask = new Mat(prev.Size(), MatType.CV_8UC1, Scalar.All(0)))
            {
                TrackerRegion inner = region;          // struct copy, region itself is untouched
                inner.Width *= 0.85f;
                inner.Height *= 0.85f;
                var poly = inner.GetCorners()
                                    .Select(c => new OpenCvSharp.Point((int)Math.Round(c.X), (int)Math.Round(c.Y)))
                    .ToArray();

                Cv2.FillConvexPoly(mask, poly, Scalar.All(255));
                pts = Cv2.GoodFeaturesToTrack(prev, MaxCorners, 0.01, 4, mask, 3, false, 0.04);
            }

            if (pts.Length < MinPoints)
                return false;

            // 2. Optical flow forwards, then backwards as a sanity check
            var winSize = new OpenCvSharp.Size(31, 31);
            Point2f[] next = (Point2f[])pts.Clone();
            Cv2.CalcOpticalFlowPyrLK(prev, curr, pts, ref next,
                out byte[] status, out float[] err, winSize, 4);

            Point2f[] back = (Point2f[])pts.Clone();
            Cv2.CalcOpticalFlowPyrLK(curr, prev, next, ref back,
                out byte[] status2, out float[] err2, winSize, 4);

            var from = new List<Point2f>();
            var to = new List<Point2f>();

            for (int i = 0; i < pts.Length; i++)
            {
                if (status[i] == 0 || status2[i] == 0)
                    continue;

                double dx = pts[i].X - back[i].X;
                double dy = pts[i].Y - back[i].Y;

                if (Math.Sqrt(dx * dx + dy * dy) > MaxForwardBackwardError)
                    continue;

                from.Add(pts[i]);
                to.Add(next[i]);
            }

            if (from.Count < MinPoints)
                return false;

            double ncx, ncy;
            double nw = region.Width, nh = region.Height, nrot = region.Rotation;

            if (!trackRotation && !trackScale)
            {
                // 3a. Translation only: median of the flow vectors
                var dxs = new double[from.Count];
                var dys = new double[from.Count];

                for (int i = 0; i < from.Count; i++)
                {
                    dxs[i] = to[i].X - from[i].X;
                    dys[i] = to[i].Y - from[i].Y;
                }

                double mdx = Median(dxs), mdy = Median(dys);

                int agree = 0;
                for (int i = 0; i < from.Count; i++)
                    if (Math.Abs(dxs[i] - mdx) <= 3 && Math.Abs(dys[i] - mdy) <= 3)
                        agree++;

                if (agree < MinPoints || agree < MinInlierRatio * from.Count)
                    return false;

                ncx = region.CenterX + mdx;
                ncy = region.CenterY + mdy;
            }
            else
            {
                // 3b. Rotation and/or scale: similarity transform fit
                using (var fromMat = Mat.FromArray(from.ToArray()))
                using (var toMat = Mat.FromArray(to.ToArray()))
                using (var inliers = new Mat())
                using (var m = Cv2.EstimateAffinePartial2D(fromMat, toMat, inliers))
                {
                    if (m == null || m.Empty())
                        return false;

                    int inlierCount = Cv2.CountNonZero(inliers);
                    if (inlierCount < MinPoints ||
                        inlierCount < MinInlierRatio * from.Count)
                        return false;

                    double a = m.At<double>(0, 0);
                    double b = m.At<double>(1, 0);
                    double tx = m.At<double>(0, 2);
                    double ty = m.At<double>(1, 2);

                    double scale = Math.Sqrt(a * a + b * b);
                    double angle = Math.Atan2(b, a) * 180.0 / Math.PI;

                    if (scale < MinScaleStep || scale > MaxScaleStep ||
                        Math.Abs(angle) > MaxRotationStepDegrees)
                        return false;

                    double cx = region.CenterX, cy = region.CenterY;
                    ncx = m.At<double>(0, 0) * cx + m.At<double>(0, 1) * cy + tx;
                    ncy = m.At<double>(1, 0) * cx + m.At<double>(1, 1) * cy + ty;

                    if (trackScale) { nw *= scale; nh *= scale; }
                    if (trackRotation) nrot += angle;
                }
            }

            // Target has left the frame, or the region has collapsed
            if (ncx < 0 || ncy < 0 || ncx > prev.Width || ncy > prev.Height)
                return false;

            if (nw < 8 || nh < 8)
                return false;

            region.CenterX = (float)ncx;
            region.CenterY = (float)ncy;
            region.Width = (float)nw;
            region.Height = (float)nh;
            region.Rotation = (float)nrot;
            return true;
        }

        private static double Median(double[] values)
        {
            var copy = (double[])values.Clone();
            Array.Sort(copy);
            return copy[copy.Length / 2];
        }

        private static Mat MakeAnchor(Mat gray, TrackerRegion r)
        {
            if (Math.Abs(r.Rotation) > 0.5f) return null;

            int w = (int)Math.Round(r.Width), h = (int)Math.Round(r.Height);
            int x = (int)Math.Round(r.CenterX - r.Width / 2f);
            int y = (int)Math.Round(r.CenterY - r.Height / 2f);

            if (x < 0 || y < 0 || x + w > gray.Width || y + h > gray.Height || w < 16 || h < 16)
                return null;

            using (var roi = new Mat(gray, new Rect(x, y, w, h)))
                return roi.Clone();
        }

        private static void RefineWithAnchor(Mat curr, Mat anchor, ref TrackerRegion region)
        {
            const int Search = 10;
            int w = anchor.Width, h = anchor.Height;
            int tlx = (int)Math.Round(region.CenterX - w / 2f);
            int tly = (int)Math.Round(region.CenterY - h / 2f);

            int wx = Math.Max(0, tlx - Search), wy = Math.Max(0, tly - Search);
            int wx2 = Math.Min(curr.Width, tlx + w + Search);
            int wy2 = Math.Min(curr.Height, tly + h + Search);

            if (wx2 - wx < w || wy2 - wy < h) return;

            using (var window = new Mat(curr, new Rect(wx, wy, wx2 - wx, wy2 - wy)))
            using (var result = new Mat())
            {
                Cv2.MatchTemplate(window, anchor, result, TemplateMatchModes.CCoeffNormed);

                double minVal, maxVal;
                OpenCvSharp.Point minLoc, maxLoc;
                Cv2.MinMaxLoc(result, out minVal, out maxVal, out minLoc, out maxLoc);

                if (maxVal < 0.7) return;     // appearance changed: trust the optical flow

                double dx = wx + maxLoc.X - tlx;
                double dy = wy + maxLoc.Y - tly;

                // Partial correction keeps it smooth and resists false matches
                region.CenterX += (float)(dx * 0.3);
                region.CenterY += (float)(dy * 0.3);
            }
        }


    }
}