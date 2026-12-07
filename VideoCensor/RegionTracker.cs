using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenCvSharp;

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
        private const double MaxForwardBackwardError = 1.0;
        private const double MinScaleStep = 0.8, MaxScaleStep = 1.25;
        private const double MaxRotationStepDegrees = 20;
        private const int BackwardChunkSize = 48;

        public static TrackResult Run(
            string videoPath,
            TrackerRegion startRegion,
            long startFrame,
            int direction,                   // +1 forwards, -1 backwards
            long? stopFrame,
            HashSet<long> keyframes,         // snapshot of manual keyframes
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

                try
                {
                    foreach (var item in ReadGray(cap, startFrame, direction, totalFrames))
                    {
                        long f = item.Key;
                        Mat curr = item.Value;

                        if (prev == null)           // the starting frame itself
                        {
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

                        if (!TryStep(prev, curr, ref region))
                        {
                            curr.Dispose();
                            return Result(TrackStopReason.Lost, lastGood, f);
                        }

                        progress.Report(new TrackProgress { Frame = f, Region = region });
                        lastGood = f;

                        prev.Dispose();
                        prev = curr;

                        if (stopFrame.HasValue && f == stopFrame.Value)
                            return Result(TrackStopReason.ReachedStopFrame, lastGood, f);
                    }

                    return Result(TrackStopReason.ReachedEnd, lastGood, lastGood);
                }
                finally
                {
                    if (prev != null) prev.Dispose();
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

        // Moves 'region' from the 'prev' frame to the 'curr' frame.
        // Returns false if the target can't be followed reliably.
        private static bool TryStep(Mat prev, Mat curr, ref TrackerRegion region)
        {
            // 1. Find features inside the (possibly rotated) region
            Point2f[] pts;
            using (var mask = new Mat(prev.Size(), MatType.CV_8UC1, Scalar.All(0)))
            {
                var poly = region.GetCorners()
                    .Select(c => new OpenCvSharp.Point((int)Math.Round(c.X), (int)Math.Round(c.Y)))
                    .ToArray();

                Cv2.FillConvexPoly(mask, poly, Scalar.All(255));
                pts = Cv2.GoodFeaturesToTrack(prev, MaxCorners, 0.01, 4, mask, 3, false, 0.04);
            }

            if (pts.Length < MinPoints)
                return false;

            // 2. Optical flow forwards, then backwards as a sanity check
            var winSize = new OpenCvSharp.Size(21, 21);
            Point2f[] next = (Point2f[])pts.Clone();
            Cv2.CalcOpticalFlowPyrLK(prev, curr, pts, ref next,
                out byte[] status, out float[] err, winSize, 3);

            Point2f[] back = (Point2f[])pts.Clone();
            Cv2.CalcOpticalFlowPyrLK(curr, prev, next, ref back,
                out byte[] status2, out float[] err2, winSize, 3);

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

            // 3. Fit rotation + uniform scale + translation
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
                double ncx = m.At<double>(0, 0) * cx + m.At<double>(0, 1) * cy + tx;
                double ncy = m.At<double>(1, 0) * cx + m.At<double>(1, 1) * cy + ty;

                // Target has left the frame
                if (ncx < 0 || ncy < 0 || ncx > prev.Width || ncy > prev.Height)
                    return false;

                float nw = (float)(region.Width * scale);
                float nh = (float)(region.Height * scale);

                if (nw < 8 || nh < 8)
                    return false;

                region.CenterX = (float)ncx;
                region.CenterY = (float)ncy;
                region.Width = nw;
                region.Height = nh;
                region.Rotation = (float)(region.Rotation + angle);
                return true;
            }
        }
    }
}