using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using OpenCvSharp;
using Drawing = System.Drawing;

namespace VideoCensor
{
    public enum EffectType
    {
        Pixelate, GaussianBlur, BoxBlur, SolidColour,
        Text, ColourShift, Glitch, Noise
    }

    public enum GlitchMode { RgbSplit, Slices, Blocks }

    public class MaskRule
    {
        public int ColorArgb { get; set; }
        public double Tolerance { get; set; } = 10;    // Lab distance, 0.5 to 40
        public bool Exclude { get; set; }              // true = protect this colour
    }

    public class EffectLayer
    {
        public EffectType Type { get; set; }
        public bool Enabled { get; set; } = true;
        public int Amount { get; set; } = 16;          // block size, blur radius, strength, grain
        public int Opacity { get; set; } = 100;        // percent
        public int ColorArgb { get; set; } = Drawing.Color.Black.ToArgb();

        // Colour mask (the first three are kept only so old projects can be migrated)
        public bool UseColourMask { get; set; }
        public bool MaskInvert { get; set; }
        public int MaskTolerance { get; set; } = 20;
        public List<int> MaskColours { get; set; } = new List<int>();
        public List<MaskRule> MaskRules { get; set; } = new List<MaskRule>();
        public int MaskGrow { get; set; }
        public int MaskMinSpeck { get; set; }

        // Optional area the effect covers instead of the whole region
        public bool UseArea { get; set; }
        public double AreaOffsetX { get; set; }
        public double AreaOffsetY { get; set; }
        public double AreaWidth { get; set; }
        public double AreaHeight { get; set; }
        public double AreaAngle { get; set; }
        public double AreaRefWidth { get; set; }
        public double AreaRefHeight { get; set; }

        // Text effect
        public string TextValue { get; set; } = "CENSORED";
        public string FontName { get; set; } = "Arial";
        public bool TextBold { get; set; } = true;
        public bool TextAutoFit { get; set; } = true;
        public int TextSizePercent { get; set; } = 50;
        public int TextColorArgb { get; set; } = Drawing.Color.White.ToArgb();
        public bool TextBackground { get; set; } = true;
        public int TextBackColorArgb { get; set; } = Drawing.Color.Black.ToArgb();

        // Colour shift effect
        public int HueShift { get; set; } = 90;
        public int Saturation { get; set; }
        public int Brightness { get; set; }

        // Glitch and noise effects
        public GlitchMode GlitchStyle { get; set; } = GlitchMode.RgbSplit;
        public bool NoiseColoured { get; set; }

        public static int DefaultAmount(EffectType t)
        {
            switch (t)
            {
                case EffectType.Pixelate: return 16;
                case EffectType.Glitch: return 12;
                case EffectType.Noise: return 2;
                default: return 10;
            }
        }

        // Re-expresses the area in pixels at the given region size (the look doesn't change)
        public void RebaseTo(float regionWidth, float regionHeight)
        {
            if (AreaRefWidth > 0 && AreaRefHeight > 0)
            {
                double sx = regionWidth / AreaRefWidth, sy = regionHeight / AreaRefHeight;
                AreaOffsetX *= sx;
                AreaOffsetY *= sy;
                AreaWidth *= sx;
                AreaHeight *= sy;
            }

            AreaRefWidth = regionWidth;
            AreaRefHeight = regionHeight;
        }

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

            AreaWidth = Math.Max(0, AreaWidth);
            AreaHeight = Math.Max(0, AreaHeight);
            AreaRefWidth = Math.Max(0, AreaRefWidth);
            AreaRefHeight = Math.Max(0, AreaRefHeight);

            TextSizePercent = Math.Clamp(TextSizePercent, 5, 100);
            HueShift = Math.Clamp(HueShift, -180, 180);
            Saturation = Math.Clamp(Saturation, -100, 100);
            Brightness = Math.Clamp(Brightness, -100, 100);
            if (string.IsNullOrEmpty(FontName)) FontName = "Arial";
            if (TextValue == null) TextValue = "";
        }
    }

    public static class EffectRenderer
    {
        // Noise and glitch are seeded by the frame number so preview and export match.
        // It is per-thread because export renders on a background thread.
        [ThreadStatic] private static long renderFrame;

        public static void Apply(Mat frame, TrackerRegion region, List<EffectLayer> effects)
        {
            Apply(frame, new[] { region }, effects);
        }

        // Several regions merged: one shape, one effect pass, no seams
        public static void Apply(Mat frame, IList<TrackerRegion> regions, List<EffectLayer> effects)
        {
            var members = new List<KeyValuePair<TrackerRegion, EffectLayer>>();
            foreach (TrackerRegion r in regions)
                members.Add(new KeyValuePair<TrackerRegion, EffectLayer>(r, null));

            ApplyGroup(frame, members, effects);
        }

        private static OpenCvSharp.Point[] PolyOf(TrackerRegion r)
        {
            return r.GetCorners()
                .Select(c => new OpenCvSharp.Point((int)Math.Round(c.X), (int)Math.Round(c.Y)))
                .ToArray();
        }

        private static Mat ShapeMat(OpenCvSharp.Rect bounds, TrackerRegion r)
        {
            var shape = new Mat(bounds.Size, MatType.CV_8UC1, Scalar.All(0));
            var local = PolyOf(r)
                .Select(p => new OpenCvSharp.Point(p.X - bounds.X, p.Y - bounds.Y))
                .ToArray();
            Cv2.FillConvexPoly(shape, local, Scalar.All(255));
            return shape;
        }

        // ---------- colour shift helpers ----------

        private static byte[] HueTable(int shiftDegrees)
        {
            var t = new byte[256];
            int s = (int)Math.Round(shiftDegrees / 2.0);          // OpenCV hue is 0-179

            for (int i = 0; i < 256; i++)
                t[i] = (byte)((((i + s) % 180) + 180) % 180);

            return t;
        }

        private static byte[] GainTable(double gain, double offset)
        {
            var t = new byte[256];

            for (int i = 0; i < 256; i++)
                t[i] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(i * gain + offset)));

            return t;
        }

        private static void ApplyTable(Mat plane, byte[] table)
        {
            using (var lut = Mat.FromArray(table))
            using (var o = new Mat())
            {
                Cv2.LUT(plane, lut, o);
                o.CopyTo(plane);
            }
        }

        // ---------- glitch ----------

        private static Mat TranslationMat(double dx, double dy)
        {
            var m = new Mat(2, 3, MatType.CV_64FC1, Scalar.All(0));
            m.Set<double>(0, 0, 1);
            m.Set<double>(1, 1, 1);
            m.Set<double>(0, 2, dx);
            m.Set<double>(1, 2, dy);
            return m;
        }

        private static void ShiftPlane(Mat plane, int dx, int dy)
        {
            using (var m = TranslationMat(dx, dy))
            using (var o = new Mat())
            {
                Cv2.WarpAffine(plane, o, m, plane.Size(),
                    InterpolationFlags.Linear, BorderTypes.Replicate);
                o.CopyTo(plane);
            }
        }

        // Copies rows y0..y0+bh of src into dst, moved sideways by dx and wrapping round
        private static void ShiftBand(Mat src, Mat dst, int y0, int bh, int dx)
        {
            int w = src.Width;
            dx = ((dx % w) + w) % w;
            if (dx == 0 || bh < 1) return;

            using (var a = new Mat(src, new OpenCvSharp.Rect(0, y0, w - dx, bh)))
            using (var b = new Mat(dst, new OpenCvSharp.Rect(dx, y0, w - dx, bh)))
                a.CopyTo(b);

            using (var c = new Mat(src, new OpenCvSharp.Rect(w - dx, y0, dx, bh)))
            using (var d = new Mat(dst, new OpenCvSharp.Rect(0, y0, dx, bh)))
                c.CopyTo(d);
        }

        private static Mat RenderGlitch(Mat roi, EffectLayer fx)
        {
            var rng = new Random(unchecked((int)(renderFrame * 7919 + 17)));
            int amount = Math.Max(1, fx.Amount);
            Mat result = roi.Clone();

            switch (fx.GlitchStyle)
            {
                case GlitchMode.RgbSplit:
                    {
                        int d = Math.Max(1, (int)Math.Round(amount * (0.5 + rng.NextDouble())));
                        int dy = rng.Next(-d / 3, d / 3 + 1);

                        Mat[] ch = Cv2.Split(roi);
                        try
                        {
                            ShiftPlane(ch[0], -d, -dy);        // blue one way
                            ShiftPlane(ch[2], d, dy);          // red the other
                            Cv2.Merge(ch, result);
                        }
                        finally
                        {
                            foreach (Mat m in ch) m.Dispose();
                        }
                        break;
                    }

                case GlitchMode.Slices:
                    {
                        int bands = 4 + amount / 3;
                        int maxShift = Math.Max(2, roi.Width * Math.Min(amount, 60) / 150);

                        for (int i = 0; i < bands; i++)
                        {
                            int bh = Math.Min(roi.Height, rng.Next(2, Math.Max(3, roi.Height / 8) + 1));
                            int y0 = rng.Next(0, roi.Height - bh + 1);
                            ShiftBand(roi, result, y0, bh, rng.Next(-maxShift, maxShift + 1));
                        }
                        break;
                    }

                default:        // Blocks
                    {
                        int count = 3 + amount / 2;
                        int reach = amount * 3;

                        for (int i = 0; i < count; i++)
                        {
                            int bw = Math.Min(roi.Width, rng.Next(8, 8 + roi.Width / 4 + 1));
                            int bh = Math.Min(roi.Height, rng.Next(4, 4 + roi.Height / 6 + 1));
                            int sx = rng.Next(0, roi.Width - bw + 1);
                            int sy = rng.Next(0, roi.Height - bh + 1);
                            int tx = Math.Max(0, Math.Min(roi.Width - bw, sx + rng.Next(-reach, reach + 1)));
                            int ty = Math.Max(0, Math.Min(roi.Height - bh, sy + rng.Next(-reach, reach + 1)));

                            using (var s = new Mat(roi, new OpenCvSharp.Rect(sx, sy, bw, bh)))
                            using (var d = new Mat(result, new OpenCvSharp.Rect(tx, ty, bw, bh)))
                                s.CopyTo(d);
                        }
                        break;
                    }
            }

            return result;
        }

        // ---------- text ----------

        private static Mat RenderText(Mat roi, EffectLayer fx,
            IList<KeyValuePair<TrackerRegion, EffectLayer>> members, OpenCvSharp.Rect bounds)
        {
            Mat result = roi.Clone();

            foreach (var m in members)
            {
                TrackerRegion area = fx.UseArea ? AreaFor(m.Key, fx) : m.Key;
                DrawTextInto(result, bounds, area, fx);
            }

            return result;
        }

        private static Drawing.Font MakeFont(string name, float px, Drawing.FontStyle style)
        {
            px = Math.Max(1f, px);

            try { return new Drawing.Font(name, px, style, Drawing.GraphicsUnit.Pixel); }
            catch (ArgumentException)
            {
                try { return new Drawing.Font(name, px, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel); }
                catch (ArgumentException)
                {
                    return new Drawing.Font("Arial", px, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
                }
            }
        }

        // Largest size at which the wrapped text fits the box and no single word is wider than it
        private static float FitFontSize(Drawing.Graphics g, string text, string fontName,
            Drawing.FontStyle style, int w, int h)
        {
            string longest = text
                .Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .OrderByDescending(s => s.Length)
                .FirstOrDefault() ?? text;

            float lo = 4f, hi = Math.Max(5f, h);

            for (int i = 0; i < 9; i++)
            {
                float mid = (lo + hi) / 2f;

                using (var font = MakeFont(fontName, mid, style))
                {
                    Drawing.SizeF full = g.MeasureString(text, font, new Drawing.SizeF(w, 100000f));
                    Drawing.SizeF word = g.MeasureString(longest, font, new Drawing.SizeF(100000f, 100000f));

                    if (full.Height <= h && word.Width <= w) lo = mid;
                    else hi = mid;
                }
            }

            return lo;
        }

        // Draws the text (and optional fill) into an upright bitmap the size of the area,
        // then rotates and places it onto 'dst' with proper transparency.
        private static void DrawTextInto(Mat dst, OpenCvSharp.Rect bounds, TrackerRegion area, EffectLayer fx)
        {
            int w = Math.Max(2, (int)Math.Round(area.Width));
            int h = Math.Max(2, (int)Math.Round(area.Height));
            if (w > 4096 || h > 4096) return;

            using (var bmp = new Drawing.Bitmap(w, h, Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
                {
                    g.Clear(fx.TextBackground
                        ? Drawing.Color.FromArgb(255, Drawing.Color.FromArgb(fx.TextBackColorArgb))
                        : Drawing.Color.Transparent);
                    g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAlias;

                    string text = fx.TextValue ?? "";
                    if (text.Length > 0)
                    {
                        Drawing.FontStyle style = fx.TextBold ? Drawing.FontStyle.Bold : Drawing.FontStyle.Regular;
                        float size = fx.TextAutoFit
                            ? FitFontSize(g, text, fx.FontName, style, w, h)
                            : Math.Max(4f, h * fx.TextSizePercent / 100f);

                        using (var font = MakeFont(fx.FontName, size, style))
                        using (var brush = new Drawing.SolidBrush(
                            Drawing.Color.FromArgb(255, Drawing.Color.FromArgb(fx.TextColorArgb))))
                        using (var sf = new Drawing.StringFormat
                        {
                            Alignment = Drawing.StringAlignment.Center,
                            LineAlignment = Drawing.StringAlignment.Center
                        })
                            g.DrawString(text, font, brush, new Drawing.RectangleF(0, 0, w, h), sf);
                    }
                }

                // Bitmap -> BGRA Mat
                using (var bgra = new Mat(h, w, MatType.CV_8UC4))
                {
                    Drawing.Imaging.BitmapData bd = bmp.LockBits(new Drawing.Rectangle(0, 0, w, h),
                        Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try
                    {
                        var row = new byte[w * 4];
                        long step = bgra.Step();

                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(IntPtr.Add(bd.Scan0, y * bd.Stride), row, 0, row.Length);
                            Marshal.Copy(row, 0, IntPtr.Add(bgra.Data, (int)(y * step)), row.Length);
                        }
                    }
                    finally
                    {
                        bmp.UnlockBits(bd);
                    }

                    // Premultiply, rotate into place, then composite over the destination
                    using (var f = new Mat())
                    using (var warped = new Mat())
                    {
                        bgra.ConvertTo(f, MatType.CV_32FC4, 1.0 / 255.0);

                        Mat[] ch = Cv2.Split(f);
                        try
                        {
                            for (int i = 0; i < 3; i++)
                                Cv2.Multiply(ch[i], ch[3], ch[i]);
                            Cv2.Merge(ch, f);
                        }
                        finally
                        {
                            foreach (Mat m in ch) m.Dispose();
                        }

                        double th = area.Rotation * Math.PI / 180.0;
                        double cos = Math.Cos(th), sin = Math.Sin(th);
                        double tx = area.CenterX - bounds.X - (cos * w / 2.0 - sin * h / 2.0);
                        double ty = area.CenterY - bounds.Y - (sin * w / 2.0 + cos * h / 2.0);

                        using (var m = new Mat(2, 3, MatType.CV_64FC1))
                        {
                            m.Set<double>(0, 0, cos); m.Set<double>(0, 1, -sin); m.Set<double>(0, 2, tx);
                            m.Set<double>(1, 0, sin); m.Set<double>(1, 1, cos); m.Set<double>(1, 2, ty);

                            Cv2.WarpAffine(f, warped, m, dst.Size(),
                                InterpolationFlags.Linear, BorderTypes.Constant, Scalar.All(0));
                        }

                        Mat[] wc = Cv2.Split(warped);
                        using (var d32 = new Mat())
                        using (var inv = new Mat())
                        {
                            Mat[] dc = null;
                            try
                            {
                                wc[3].ConvertTo(inv, MatType.CV_32FC1, -1.0, 1.0);      // 1 - alpha

                                dst.ConvertTo(d32, MatType.CV_32FC3, 1.0 / 255.0);
                                dc = Cv2.Split(d32);

                                for (int i = 0; i < 3; i++)
                                {
                                    using (var tmp = new Mat())
                                    {
                                        Cv2.Multiply(dc[i], inv, tmp);
                                        Cv2.Add(tmp, wc[i], dc[i]);
                                    }
                                }

                                Cv2.Merge(dc, d32);
                                d32.ConvertTo(dst, MatType.CV_8UC3, 255.0);
                            }
                            finally
                            {
                                foreach (Mat m in wc) m.Dispose();
                                if (dc != null) foreach (Mat m in dc) m.Dispose();
                            }
                        }
                    }
                }
            }
        }

        // The area an effect covers for a given region on a given frame
        public static TrackerRegion AreaFor(TrackerRegion r, EffectLayer fx)
        {
            if (!fx.UseArea || fx.AreaRefWidth <= 0 || fx.AreaRefHeight <= 0)
                return r;

            double sx = r.Width / fx.AreaRefWidth, sy = r.Height / fx.AreaRefHeight;
            double th = r.Rotation * Math.PI / 180.0;
            double cos = Math.Cos(th), sin = Math.Sin(th);
            double lx = fx.AreaOffsetX * sx, ly = fx.AreaOffsetY * sy;

            TrackerRegion a = r;
            a.CenterX = (float)(r.CenterX + lx * cos - ly * sin);
            a.CenterY = (float)(r.CenterY + lx * sin + ly * cos);
            a.Width = (float)Math.Max(1, fx.AreaWidth * sx);
            a.Height = (float)Math.Max(1, fx.AreaHeight * sy);
            a.Rotation = (float)(r.Rotation + fx.AreaAngle);
            return a;
        }

        private static bool MaskActive(EffectLayer e)
        {
            return e != null && e.UseColourMask && e.MaskRules != null && e.MaskRules.Count > 0;
        }

        // Each member is a region plus (optionally) the effect layer whose colour mask applies to it.
        // The effect itself (type, size, opacity, area) always comes from 'effects'.
        public static void ApplyGroup(Mat frame,
            IList<KeyValuePair<TrackerRegion, EffectLayer>> members, List<EffectLayer> effects)
        {
            if (members.Count == 0)
                return;

            // The working area must cover every region and every effect area
            var polys = new List<OpenCvSharp.Point[]>();
            foreach (var m in members)
            {
                polys.Add(PolyOf(m.Key));

                foreach (EffectLayer fx in effects)
                    if (fx.Enabled && fx.UseArea)
                        polys.Add(PolyOf(AreaFor(m.Key, fx)));
            }

            OpenCvSharp.Rect union = Cv2.BoundingRect(polys[0]);
            for (int i = 1; i < polys.Count; i++)
                union = OpenCvSharp.Rect.Union(union, Cv2.BoundingRect(polys[i]));

            OpenCvSharp.Rect bounds = OpenCvSharp.Rect.Intersect(
                union, new OpenCvSharp.Rect(0, 0, frame.Width, frame.Height));

            if (bounds.Width < 2 || bounds.Height < 2)
                return;

            using (var roi = new Mat(frame, bounds))                       // shares frame's pixels
            {
                Mat original = null;

                try
                {
                    // Colour masks are measured on the untouched pixels, before any layer changes them
                    if (effects.Any(MaskActive) || members.Any(m => MaskActive(m.Value)))
                        original = roi.Clone();

                    for (int li = 0; li < effects.Count; li++)
                    {
                        EffectLayer fx = effects[li];
                        if (!fx.Enabled) continue;

                        using (var layerMask = new Mat(bounds.Size, MatType.CV_8UC1, Scalar.All(0)))
                        {
                            for (int i = 0; i < members.Count; i++)
                            {
                                TrackerRegion reg = fx.UseArea
                                    ? AreaFor(members[i].Key, fx) : members[i].Key;

                                EffectLayer src = (li == 0 && members[i].Value != null)
                                    ? members[i].Value : fx;

                                using (Mat shape = ShapeMat(bounds, reg))
                                {
                                    if (MaskActive(src))
                                    {
                                        // The member's colours, but the shared effect's type and block size
                                        EffectLayer probe = ReferenceEquals(src, fx) ? fx : new EffectLayer
                                        {
                                            Type = fx.Type,
                                            Amount = fx.Amount,
                                            UseColourMask = true,
                                            MaskRules = src.MaskRules,
                                            MaskGrow = src.MaskGrow,
                                            MaskMinSpeck = src.MaskMinSpeck
                                        };

                                        using (Mat cm = BuildColourMask(original, probe))
                                        using (var part = new Mat())
                                        {
                                            Cv2.BitwiseAnd(shape, cm, part);
                                            Cv2.BitwiseOr(layerMask, part, layerMask);
                                        }
                                    }
                                    else
                                    {
                                        Cv2.BitwiseOr(layerMask, shape, layerMask);
                                    }
                                }
                            }

                            using (Mat result = fx.Type == EffectType.Text
     ? RenderText(roi, fx, members, bounds)
     : Render(roi, fx))
                            {
                                if (fx.Opacity < 100)
                                {
                                    double a = fx.Opacity / 100.0;
                                    Cv2.AddWeighted(roi, 1.0 - a, result, a, 0, result);
                                }

                                result.CopyTo(roi, layerMask);
                            }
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

                case EffectType.Text:
                    return roi.Clone();             // text is drawn by RenderText, never reaches here

                case EffectType.ColourShift:
                    {
                        var result = new Mat();
                        using (var hsv = new Mat())
                        {
                            Cv2.CvtColor(roi, hsv, ColorConversionCodes.BGR2HSV);
                            Mat[] ch = Cv2.Split(hsv);
                            try
                            {
                                ApplyTable(ch[0], HueTable(fx.HueShift));
                                ApplyTable(ch[1], GainTable(1.0 + fx.Saturation / 100.0, 0));
                                ApplyTable(ch[2], GainTable(1.0, fx.Brightness * 2.55));
                                Cv2.Merge(ch, hsv);
                            }
                            finally
                            {
                                foreach (Mat m in ch) m.Dispose();
                            }

                            Cv2.CvtColor(hsv, result, ColorConversionCodes.HSV2BGR);
                        }
                        return result;
                    }

                case EffectType.Glitch:
                    return RenderGlitch(roi, fx);

                case EffectType.Noise:
                    {
                        int g = Math.Max(1, fx.Amount);
                        int sw = Math.Max(1, roi.Width / g);
                        int sh = Math.Max(1, roi.Height / g);
                        int channels = fx.NoiseColoured ? 3 : 1;

                        var data = new byte[sw * sh * channels];
                        new Random(unchecked((int)(renderFrame * 7919 + 101))).NextBytes(data);

                        using (var small = new Mat(sh, sw, fx.NoiseColoured ? MatType.CV_8UC3 : MatType.CV_8UC1))
                        using (var big = new Mat())
                        {
                            Marshal.Copy(data, 0, small.Data, data.Length);       // a fresh Mat has no row padding
                            Cv2.Resize(small, big, roi.Size(), 0, 0, InterpolationFlags.Nearest);

                            var result = new Mat();
                            if (fx.NoiseColoured) big.CopyTo(result);
                            else Cv2.CvtColor(big, result, ColorConversionCodes.GRAY2BGR);
                            return result;
                        }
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
            renderFrame = frameIndex;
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

                    var regions = new List<KeyValuePair<TrackerRegion, EffectLayer>>();
                    foreach (Tracker m in members)
                    {
                        if (!m.Enabled || !m.IsSolidAt(frameIndex))
                            continue;

                        TrackerRegion? r = m.GetRegionAt(frameIndex);
                        if (r.HasValue)
                            regions.Add(new KeyValuePair<TrackerRegion, EffectLayer>(
                                r.Value, m.Effects.Count > 0 ? m.Effects[0] : null));
                    }

                    if (regions.Count > 0)
                    {
                        ApplyGroup(frame, regions, lead.Effects);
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