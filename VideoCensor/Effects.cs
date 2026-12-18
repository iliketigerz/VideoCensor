using System;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;
using System.Runtime.InteropServices;

namespace VideoCensor
{
    public enum EffectType { Pixelate, GaussianBlur, BoxBlur, SolidColour }

    public class EffectLayer
    {
        public EffectType Type { get; set; }
        public bool Enabled { get; set; } = true;
        public int Amount { get; set; } = 16;      // block size or blur radius
        public int Opacity { get; set; } = 100;     // percent
        public int ColorArgb { get; set; } = System.Drawing.Color.Black.ToArgb();

        public bool UseColourMask { get; set; }
        public bool MaskInvert { get; set; }               // true = affect everything EXCEPT the colours
        public int MaskTolerance { get; set; } = 20;       // Lab distance
        public List<int> MaskColours { get; set; } = new List<int>();   // ARGB values
        public List<MaskRule> MaskRules { get; set; } = new List<MaskRule>();
        public int MaskGrow { get; set; }                  // pixels

        public int MaskMinSpeck { get; set; }

        public void Sanitise()
        {
            if (MaskColours == null) MaskColours = new List<int>();
            if (MaskRules == null) MaskRules = new List<MaskRule>();

            // Projects saved before per-colour rules: convert once
            if (MaskColours.Count > 0)
            {
                foreach (int argb in MaskColours)
                    MaskRules.Add(new MaskRule
                    {
                        ColorArgb = argb,
                        Tolerance = MaskTolerance,
                        Exclude = MaskInvert
                    });
                MaskColours.Clear();
            }

            MaskRules.RemoveAll(r => r == null);
            foreach (MaskRule r in MaskRules)
                r.Tolerance = Math.Clamp(r.Tolerance, 0.5, 40.0);

            MaskTolerance = Math.Clamp(MaskTolerance, 1, 100);
            MaskGrow = Math.Clamp(MaskGrow, 0, 40);
            MaskMinSpeck = Math.Clamp(MaskMinSpeck, 0, 2000);
        }

        public static int DefaultAmount(EffectType t) =>
            t == EffectType.Pixelate ? 16 : 10;
    }

    public class MaskRule
    {
        public int ColorArgb { get; set; }
        public double Tolerance { get; set; } = 10;    // Lab distance, 0.5 to 4
        public bool Exclude { get; set; }              // true = protect this colour
    }

    public static class EffectRenderer
    {
        public static void Apply(Mat frame, TrackerRegion region, List<EffectLayer> effects)
        {
            Apply(frame, new[] { region }, effects);
        }

        // Several regions merged: one shape, one effect pass, no seams
        public static void Apply(Mat frame, IList<TrackerRegion> regions, List<EffectLayer> effects)
        {
            if (regions.Count == 0)
                return;

            var polys = regions
                .Select(r => r.GetCorners()
                    .Select(c => new OpenCvSharp.Point((int)Math.Round(c.X), (int)Math.Round(c.Y)))
                    .ToArray())
                .ToList();

            OpenCvSharp.Rect union = Cv2.BoundingRect(polys[0]);
            for (int i = 1; i < polys.Count; i++)
                union = OpenCvSharp.Rect.Union(union, Cv2.BoundingRect(polys[i]));

            OpenCvSharp.Rect bounds = OpenCvSharp.Rect.Intersect(
                union, new OpenCvSharp.Rect(0, 0, frame.Width, frame.Height));

            if (bounds.Width < 2 || bounds.Height < 2)
                return;

            using (var roi = new Mat(frame, bounds))                       // shares frame's pixels
            using (var shape = new Mat(bounds.Size, MatType.CV_8UC1, Scalar.All(0)))
            {
                foreach (var poly in polys)
                {
                    var local = poly
                        .Select(p => new OpenCvSharp.Point(p.X - bounds.X, p.Y - bounds.Y))
                        .ToArray();
                    Cv2.FillConvexPoly(shape, local, Scalar.All(255));
                }

                // Colour masks are measured on the untouched pixels, before any layer changes them
                Mat original = null;

                try
                {
                    foreach (EffectLayer fx in effects)
                    {
                        if (!fx.Enabled) continue;

                        Mat colourMask = null;
                        Mat layerMask = shape;

                        try
                        {
                            if (fx.UseColourMask && fx.MaskRules != null && fx.MaskRules.Count > 0)
                            {
                                if (original == null) original = roi.Clone();

                                colourMask = BuildColourMask(original, fx);
                                layerMask = new Mat();
                                Cv2.BitwiseAnd(shape, colourMask, layerMask);
                            }

                            using (Mat result = Render(roi, fx))
                            {
                                if (fx.Opacity < 100)
                                {
                                    double a = fx.Opacity / 100.0;
                                    Cv2.AddWeighted(roi, 1.0 - a, result, a, 0, result);
                                }

                                result.CopyTo(roi, layerMask);
                            }
                        }
                        finally
                        {
                            if (layerMask != shape) layerMask.Dispose();
                            if (colourMask != null) colourMask.Dispose();
                        }
                    }
                }
                finally
                {
                    if (original != null) original.Dispose();
                }
            }
        }

        // 255 where the effect applies.
        // Order: included colours, minus protected colours, minus specks, grown, minus protected again.
        // Protected pixels therefore never seed growth and are never covered.
        public static Mat BuildColourMask(Mat source, EffectLayer fx)
        {
            Mat include = null, protect = null;

            using (var smooth = new Mat())
            using (var f = new Mat())
            using (var lab = new Mat())
            {
                Cv2.GaussianBlur(source, smooth, new OpenCvSharp.Size(3, 3), 0);
                smooth.ConvertTo(f, MatType.CV_32FC3, 1.0 / 255.0);
                Cv2.CvtColor(f, lab, ColorConversionCodes.BGR2Lab);

                foreach (MaskRule rule in fx.MaskRules)
                {
                    using (Mat hit = MatchColour(lab, rule))
                    {
                        if (rule.Exclude)
                        {
                            if (protect == null) protect = hit.Clone();
                            else Cv2.BitwiseOr(protect, hit, protect);
                        }
                        else
                        {
                            if (include == null) include = hit.Clone();
                            else Cv2.BitwiseOr(include, hit, include);
                        }
                    }
                }
            }

            if (protect != null)
                protect = Median3(protect);

            Mat result;

            if (include != null)
            {
                include = Median3(include);

                if (protect != null)
                    CutOut(include, protect);

                if (fx.MaskMinSpeck > 0)
                    RemoveSpecks(include, fx.MaskMinSpeck);

                if (fx.MaskGrow > 0)
                {
                    int k = fx.MaskGrow * 2 + 1;
                    using (var kernel = Cv2.GetStructuringElement(
                        MorphShapes.Rect, new OpenCvSharp.Size(k, k)))
                        Cv2.Dilate(include, include, kernel);
                }

                // Pixelate works in blocks, so cover every block the colour touches
                if (fx.Type == EffectType.Pixelate)
                    SnapToBlocks(include, fx.Amount);

                if (protect != null)
                    CutOut(include, protect);

                result = include;
            }
            else
            {
                // Only protect rules: everything except the protected colours
                result = new Mat(source.Size(), MatType.CV_8UC1, Scalar.All(255));
                if (protect != null)
                    CutOut(result, protect);
            }

            if (protect != null)
                protect.Dispose();

            return result;
        }

        // Clears 'mask' wherever 'protect' is set
        private static void CutOut(Mat mask, Mat protect)
        {
            using (var inv = new Mat())
            {
                Cv2.BitwiseNot(protect, inv);
                Cv2.BitwiseAnd(mask, inv, mask);
            }
        }

        // Deletes connected blobs of fewer than minArea pixels (8-way connectivity)
        private static void RemoveSpecks(Mat mask, int minArea)
        {
            using (var labels = new Mat())
            using (var stats = new Mat())
            using (var centroids = new Mat())
            {
                int n = Cv2.ConnectedComponentsWithStats(
                    mask, labels, stats, centroids, PixelConnectivity.Connectivity8, MatType.CV_32S);

                if (n <= 1)
                    return;

                var keep = new bool[n];
                bool removedAny = false;

                for (int i = 1; i < n; i++)
                {
                    keep[i] = stats.At<int>(i, (int)ConnectedComponentsTypes.Area) >= minArea;
                    if (!keep[i]) removedAny = true;
                }

                if (!removedAny)
                    return;

                int total = mask.Width * mask.Height;
                var lab = new int[total];
                var outBytes = new byte[total];

                Marshal.Copy(labels.Data, lab, 0, total);
                for (int p = 0; p < total; p++)
                    if (lab[p] > 0 && keep[lab[p]])
                        outBytes[p] = 255;

                Marshal.Copy(outBytes, 0, mask.Data, total);
            }
        }

        private static Mat MatchColour(Mat lab, MaskRule rule)
        {
            Scalar key = ToLab(System.Drawing.Color.FromArgb(rule.ColorArgb));

            using (var keyMat = new Mat(lab.Size(), MatType.CV_32FC3, key))
            using (var diff = new Mat())
            using (var sq = new Mat())
            using (var dist = new Mat())
            using (var hit32 = new Mat())
            {
                Cv2.Subtract(lab, keyMat, diff);
                Cv2.Multiply(diff, diff, sq);

                Mat[] ch = Cv2.Split(sq);
                try
                {
                    Cv2.Add(ch[0], ch[1], dist);
                    Cv2.Add(dist, ch[2], dist);
                }
                finally
                {
                    foreach (Mat m in ch) m.Dispose();
                }

                Cv2.Sqrt(dist, dist);
                Cv2.Threshold(dist, hit32, rule.Tolerance, 255, ThresholdTypes.BinaryInv);

                var hit = new Mat();
                hit32.ConvertTo(hit, MatType.CV_8UC1);
                return hit;
            }
        }

        // Median-filters and disposes the input
        private static Mat Median3(Mat m)
        {
            var o = new Mat();
            Cv2.MedianBlur(m, o, 3);
            m.Dispose();
            return o;
        }

        // Any block (on the same grid the pixelate effect uses) containing mask becomes fully masked
        private static void SnapToBlocks(Mat mask, int block)
        {
            block = Math.Max(2, block);

            using (var small = new Mat())
            {
                Cv2.Resize(mask, small,
                    new OpenCvSharp.Size(Math.Max(1, mask.Width / block), Math.Max(1, mask.Height / block)),
                    0, 0, InterpolationFlags.Area);
                Cv2.Threshold(small, small, 0, 255, ThresholdTypes.Binary);
                Cv2.Resize(small, mask, mask.Size(), 0, 0, InterpolationFlags.Nearest);
            }
        }

        private static Scalar ToLab(System.Drawing.Color c)
        {
            using (var px = new Mat(1, 1, MatType.CV_32FC3,
                new Scalar(c.B / 255.0, c.G / 255.0, c.R / 255.0)))
            using (var lab = new Mat())
            {
                Cv2.CvtColor(px, lab, ColorConversionCodes.BGR2Lab);
                Vec3f v = lab.At<Vec3f>(0, 0);
                return new Scalar(v.Item0, v.Item1, v.Item2);
            }
        }

        private static Mat Render(Mat roi, EffectLayer fx)
        {
            int k = Math.Max(1, fx.Amount) * 2 + 1;

            switch (fx.Type)
            {
                case EffectType.Pixelate:
                    {
                        int block = Math.Max(2, fx.Amount);
                        var result = new Mat();
                        using (var small = new Mat())
                        {
                            Cv2.Resize(roi, small,
                                new OpenCvSharp.Size(Math.Max(1, roi.Width / block), Math.Max(1, roi.Height / block)),
                                0, 0, InterpolationFlags.Area);
                            Cv2.Resize(small, result, roi.Size(), 0, 0, InterpolationFlags.Nearest);
                        }
                        return result;
                    }

                case EffectType.GaussianBlur:
                    {
                        var result = new Mat();
                        Cv2.GaussianBlur(roi, result, new OpenCvSharp.Size(k, k), 0);
                        return result;
                    }

                case EffectType.BoxBlur:
                    {
                        var result = new Mat();
                        Cv2.Blur(roi, result, new OpenCvSharp.Size(k, k));
                        return result;
                    }

                default:
                    {
                        var c = System.Drawing.Color.FromArgb(fx.ColorArgb);
                        return new Mat(roi.Size(), roi.Type(), new Scalar(c.B, c.G, c.R));
                    }
            }
        }

        // Applies every enabled tracker's effects for one frame. Used by export.
        public static void ApplyTrackers(Mat frame, IEnumerable<Tracker> trackers, long frameIndex)
        {
            ApplyTrackers(frame, trackers, frameIndex, null);
        }

        // 'include' limits which regions show (the preview's selected/all setting); null = all.
        // Returns true if anything was drawn.
        public static bool ApplyTrackers(Mat frame, IEnumerable<Tracker> trackers,
            long frameIndex, Func<Tracker, bool> include)
        {
            var list = trackers.ToList();
            var doneGroups = new HashSet<int>();
            bool any = false;

            foreach (Tracker t in list)
            {
                if (t.MergeGroup > 0)
                {
                    if (!doneGroups.Add(t.MergeGroup))
                        continue;

                    var members = list.Where(m => m.MergeGroup == t.MergeGroup).ToList();

                    if (include != null && !members.Any(include))
                        continue;

                    // The group uses the first member (in list order) that has an effect
                    Tracker lead = members.FirstOrDefault(m => m.Enabled && m.Effects.Count > 0);
                    if (lead == null)
                        continue;

                    var regions = new List<TrackerRegion>();
                    foreach (Tracker m in members)
                    {
                        if (!m.Enabled || !m.IsSolidAt(frameIndex))
                            continue;

                        TrackerRegion? r = m.GetRegionAt(frameIndex);
                        if (r.HasValue)
                            regions.Add(r.Value);
                    }

                    if (regions.Count > 0)
                    {
                        Apply(frame, regions, lead.Effects);
                        any = true;
                    }
                }
                else
                {
                    if (!t.Enabled || t.Effects.Count == 0 || !t.IsSolidAt(frameIndex))
                        continue;

                    if (include != null && !include(t))
                        continue;

                    TrackerRegion? region = t.GetRegionAt(frameIndex);
                    if (region.HasValue)
                    {
                        Apply(frame, region.Value, t.Effects);
                        any = true;
                    }
                }
            }

            return any;
        }

    }
}