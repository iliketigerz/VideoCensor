using System;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;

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

        public static int DefaultAmount(EffectType t) =>
            t == EffectType.Pixelate ? 16 : 10;
    }

    public static class EffectRenderer
    {
        // Applies the effects inside 'region' directly onto 'frame' (BGR, 8-bit).
        public static void Apply(Mat frame, TrackerRegion region, List<EffectLayer> effects)
        {
            var pts = region.GetCorners()
                .Select(c => new OpenCvSharp.Point((int)Math.Round(c.X), (int)Math.Round(c.Y)))
                .ToArray();

            Rect bounds = Rect.Intersect(
                Cv2.BoundingRect(pts), new Rect(0, 0, frame.Width, frame.Height));

            if (bounds.Width < 2 || bounds.Height < 2)
                return;

            using (var roi = new Mat(frame, bounds))                       // shares frame's pixels
            using (var mask = new Mat(bounds.Size, MatType.CV_8UC1, Scalar.All(0)))
            {
                var local = pts.Select(p => new OpenCvSharp.Point(p.X - bounds.X, p.Y - bounds.Y)).ToArray();
                Cv2.FillConvexPoly(mask, local, Scalar.All(255));

                foreach (EffectLayer fx in effects)
                {
                    if (!fx.Enabled) continue;

                    using (Mat result = Render(roi, fx))
                    {
                        if (fx.Opacity < 100)
                        {
                            double a = fx.Opacity / 100.0;
                            Cv2.AddWeighted(roi, 1.0 - a, result, a, 0, result);
                        }

                        result.CopyTo(roi, mask);
                    }
                }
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
    }
}