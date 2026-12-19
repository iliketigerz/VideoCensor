using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using static VideoCensor.TrackerRegion;

namespace VideoCensor
{
    public class TimelineControl : Control
    {
        private const int LabelWidth = 130;
        private const int RulerHeight = 22;
        private const int LaneHeight = 26;
        private const int GripHit = 5;

        private enum DragMode { None, Scrub, Start, End }
        private enum SegState { Solid, Held, Lost }
        private struct Seg { public long Start, End; public SegState State; }

        private long totalFrames, currentFrame;
        private double firstVisible, pixelsPerFrame = 1;
        private bool fitAll = true;
        private int scrollY;
        private DragMode drag;
        private Tracker dragTracker;
        private TrackerSection dragSection;
        private Tracker selected;

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IList<Tracker> Trackers { get; set; } = new List<Tracker>();

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ReadOnly { get; set; }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Tracker SelectedTracker
        {
            get => selected;
            set { selected = value; Invalidate(); }
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public long TotalFrames
        {
            get => totalFrames;
            set { totalFrames = Math.Max(0, value); fitAll = true; Refit(); Invalidate(); }
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public long CurrentFrame
        {
            get => currentFrame;
            set { 
                currentFrame = value; 
                EnsureVisible(value); 
                Invalidate();
                Update();
            }
        }

        public event Action<long> FrameRequested;
        public event Action<Tracker> TrackerSelected;
        public event Action TrackerChanged;

        public event Action<Tracker> SplitRequested;
        public event Action<Tracker, TrackerSection> DeleteBlockRequested;

        public event Action<string> EditCompleted;

        public TimelineControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(32, 32, 32);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 8.5f);
        }

        // ---------- geometry ----------

        private int TrackWidth => Math.Max(1, Width - LabelWidth - 1);
        private double VisibleFrames => TrackWidth / pixelsPerFrame;
        private double MinPpf => totalFrames > 0 ? (double)TrackWidth / totalFrames : 1;

        private float FrameToX(double frame) =>
            (float)(LabelWidth + (frame - firstVisible) * pixelsPerFrame);

        private long XToFrame(int x)
        {
            long f = (long)Math.Floor((x - LabelWidth) / pixelsPerFrame + firstVisible);
            return Math.Max(0, Math.Min(totalFrames - 1, f));
        }

        // Nearest frame boundary (used when dragging the lane ends)
        private long XToBoundary(int x)
        {
            long b = (long)Math.Round((x - LabelWidth) / pixelsPerFrame + firstVisible);
            return Math.Max(0, Math.Min(totalFrames, b));
        }

        private void Refit()
        {
            pixelsPerFrame = MinPpf;
            firstVisible = 0;
        }

        private void ClampScroll()
        {
            pixelsPerFrame = Math.Max(pixelsPerFrame, MinPpf);
            double maxFirst = Math.Max(0, totalFrames - VisibleFrames);
            firstVisible = Math.Max(0, Math.Min(maxFirst, firstVisible));
        }

        private void ClampScrollY()
        {
            int maxScroll = Math.Max(0, Trackers.Count * LaneHeight - (Height - RulerHeight));
            scrollY = Math.Max(0, Math.Min(maxScroll, scrollY));
        }

        private void EnsureVisible(long frame)
        {
            if (drag == DragMode.Scrub || totalFrames <= 0) return;

            double vis = VisibleFrames;
            if (frame < firstVisible || frame >= firstVisible + vis)
            {
                firstVisible = frame - vis * 0.1;
                ClampScroll();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (fitAll) Refit(); else ClampScroll();
        }

        // ---------- segments ----------

        private static void AddSeg(List<Seg> segs, long start, long end, SegState state)
        {
            if (end < start) return;

            if (segs.Count > 0)
            {
                Seg last = segs[segs.Count - 1];
                if (last.State == state && last.End + 1 == start)
                {
                    last.End = end;
                    segs[segs.Count - 1] = last;
                    return;
                }
            }

            segs.Add(new Seg { Start = start, End = end, State = state });
        }

        // Solid = frame has real data. Held = no data, holding the previous
        // region (dashed in the preview). Lost = tracking failed (no region).
        private static List<Seg> BuildSegments(Tracker t)
        {
            var segs = new List<Seg>();

            foreach (TrackerSection sec in t.Sections)
            {
                if (t.Kind == RegionKind.Fixed)
                {
                    AddSeg(segs, sec.Start, sec.End, SegState.Solid);   // no red or hatched bars for fixed regions
                    continue;
                }

                var keys = t.Frames.Keys
                    .Where(k => k >= sec.Start && k <= sec.End)
                    .OrderBy(k => k)
                    .ToList();

                for (int i = 0; i < keys.Count; i++)
                {
                    long f = keys[i];
                    long next = i + 1 < keys.Count ? keys[i + 1] : sec.End + 1;

                    if (t.Frames[f].Lost)
                    {
                        AddSeg(segs, f, next - 1, SegState.Lost);
                    }
                    else if (t.Kind == RegionKind.Fixed)
                    {
                        AddSeg(segs, f, next - 1, SegState.Solid);   // fixed regions are solid across the block
                    }
                    else
                    {
                        AddSeg(segs, f, f, SegState.Solid);
                        AddSeg(segs, f + 1, next - 1, SegState.Held);
                    }
                }
            }

            return segs;
        }

        // ---------- painting ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            if (totalFrames <= 0) return;

            ClampScrollY();

            var trackArea = new Rectangle(
                LabelWidth, RulerHeight, TrackWidth + 1, Math.Max(0, Height - RulerHeight));

            for (int i = 0; i < Trackers.Count; i++)
            {
                int y = RulerHeight + i * LaneHeight - scrollY;
                if (y + LaneHeight < RulerHeight || y > Height) continue;
                DrawLane(g, Trackers[i], y, trackArea);
            }

            DrawRuler(g);
            DrawPlayhead(g);
        }

        private void DrawLane(Graphics g, Tracker t, int y, Rectangle trackArea)
        {
            bool sel = t == selected;

            // Label column
            g.SetClip(new Rectangle(0, RulerHeight, LabelWidth, Math.Max(0, Height - RulerHeight)));

            using (var bg = new SolidBrush(sel ? Color.FromArgb(70, 70, 95) : Color.FromArgb(44, 44, 44)))
                g.FillRectangle(bg, 0, y, LabelWidth, LaneHeight - 1);

            var swatch = new Rectangle(6, y + 7, 12, 12);
            using (var fill = new SolidBrush(t.Color))
            using (var outline = new Pen(t.Color))
            {
                if (t.Enabled) g.FillRectangle(fill, swatch);
                g.DrawRectangle(outline, swatch);
            }

            using (var sf = new StringFormat
            {
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            })
            using (var tb = new SolidBrush(t.Enabled ? ForeColor : Color.Gray))
            {
                g.DrawString(t.Kind == RegionKind.Fixed ? t.Name + " (fixed)" : t.Name, Font, tb,
                    new RectangleF(24, y + 5, LabelWidth - 28, LaneHeight - 6), sf);
            }

            // Track area
            g.SetClip(trackArea);

            using (var lane = new SolidBrush(sel ? Color.FromArgb(52, 52, 68) : Color.FromArgb(38, 38, 38)))
                g.FillRectangle(lane, LabelWidth, y, TrackWidth + 1, LaneHeight - 1);

            // Block backgrounds
            using (var range = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            {
                foreach (TrackerSection sec in t.Sections)
                {
                    float sx0 = FrameToX(sec.Start);
                    float sx1 = FrameToX(sec.End + 1);
                    g.FillRectangle(range, sx0, y + 2, Math.Max(2f, sx1 - sx0), LaneHeight - 5);
                }
            }

            Color baseCol = t.Enabled ? t.Color : Color.FromArgb(110, 110, 110);

            using (var solid = new SolidBrush(baseCol))
            using (var held = new HatchBrush(HatchStyle.WideUpwardDiagonal,
                       baseCol, Color.FromArgb(60, baseCol)))
            using (var lost = new SolidBrush(Color.FromArgb(210, 200, 55, 55)))
            {
                foreach (Seg s in BuildSegments(t))
                {
                    float sx = FrameToX(s.Start);
                    float ex = FrameToX(s.End + 1);
                    if (ex < LabelWidth || sx > Width) continue;

                    Brush brush;
                    if (s.State == SegState.Solid) brush = solid;
                    else if (s.State == SegState.Held) brush = held;
                    else brush = lost;

                    g.FillRectangle(brush, sx, y + 6, Math.Max(1f, ex - sx), LaneHeight - 13);
                }
            }

            // Manual keyframe diamonds
            foreach (var kv in t.Frames)
            {
                if (kv.Value.Lost || kv.Value.Source != KeyframeSource.Manual) continue;
                if (!t.InAnySection(kv.Key)) continue;

                float cx = FrameToX(kv.Key + 0.5);
                float cy = y + LaneHeight / 2f;
                if (cx < LabelWidth - 6 || cx > Width + 6) continue;

                var pts = new[]
                {
            new PointF(cx, cy - 6), new PointF(cx + 6, cy),
            new PointF(cx, cy + 6), new PointF(cx - 6, cy)
        };
                g.FillPolygon(Brushes.White, pts);
                g.DrawPolygon(Pens.Black, pts);
            }

            // Start / end grips for every block
            using (var grip = new SolidBrush(sel ? Color.White : Color.Silver))
            {
                foreach (TrackerSection sec in t.Sections)
                {
                    float gx0 = FrameToX(sec.Start);
                    float gx1 = FrameToX(sec.End + 1);
                    g.FillRectangle(grip, gx0, y + 2, 4, LaneHeight - 5);
                    g.FillRectangle(grip, gx1 - 4, y + 2, 4, LaneHeight - 5);
                }
            }

            using (var sep = new Pen(Color.FromArgb(20, 20, 20)))
                g.DrawLine(sep, LabelWidth, y + LaneHeight - 1, Width, y + LaneHeight - 1);

            g.ResetClip();
        }

        private void DrawRuler(Graphics g)
        {
            g.ResetClip();

            using (var bg = new SolidBrush(Color.FromArgb(24, 24, 24)))
                g.FillRectangle(bg, 0, 0, Width, RulerHeight);

            g.SetClip(new Rectangle(LabelWidth, 0, TrackWidth + 1, RulerHeight));

            // Pick a 1-2-5 step so labels are at least ~70px apart
            double minStep = 70.0 / pixelsPerFrame;
            long step = 1;
            long[] mult = { 1, 2, 5 };
            long scale = 1;
            bool found = false;

            while (!found)
            {
                foreach (long m in mult)
                {
                    if (m * scale >= minStep) { step = m * scale; found = true; break; }
                }
                if (!found) scale *= 10;
            }

            long first = (long)Math.Floor(firstVisible / step) * step;
            long last = (long)Math.Ceiling(firstVisible + VisibleFrames);

            using (var pen = new Pen(Color.FromArgb(110, 110, 110)))
            using (var tb = new SolidBrush(Color.FromArgb(170, 170, 170)))
            {
                for (long f = first; f <= last && f <= totalFrames; f += step)
                {
                    float x = FrameToX(f);
                    g.DrawLine(pen, x, RulerHeight - 8, x, RulerHeight);
                    g.DrawString(f.ToString(), Font, tb, x + 2, 2);
                }
            }

            g.ResetClip();
        }

        private void DrawPlayhead(Graphics g)
        {
            float x = FrameToX(currentFrame + 0.5);
            if (x < LabelWidth || x > Width) return;

            g.SetClip(new Rectangle(LabelWidth, 0, TrackWidth + 1, Height));

            float w = Math.Max(1f, (float)pixelsPerFrame);
            using (var fill = new SolidBrush(Color.FromArgb(50, 255, 90, 60)))
                g.FillRectangle(fill, FrameToX(currentFrame), RulerHeight, w, Height - RulerHeight);

            using (var pen = new Pen(Color.OrangeRed, 2))
                g.DrawLine(pen, x, 0, x, Height);

            g.ResetClip();
        }

        // ---------- mouse ----------

        private Tracker LaneAt(int y)
        {
            if (y < RulerHeight) return null;
            int i = (y - RulerHeight + scrollY) / LaneHeight;
            return i >= 0 && i < Trackers.Count ? Trackers[i] : null;
        }

        // Nearest grip of any block within reach of x
        private bool FindGrip(Tracker t, int x, out TrackerSection sec, out DragMode mode)
        {
            sec = null;
            mode = DragMode.None;
            float best = GripHit + 0.5f;

            foreach (TrackerSection s in t.Sections)
            {
                float dEnd = Math.Abs(x - FrameToX(s.End + 1));
                float dStart = Math.Abs(x - FrameToX(s.Start));

                if (dEnd < best) { best = dEnd; sec = s; mode = DragMode.End; }
                if (dStart < best) { best = dStart; sec = s; mode = DragMode.Start; }
            }

            return sec != null;
        }

        private void Request(long frame)
        {
            if (frame == currentFrame) return;
            FrameRequested?.Invoke(frame);
        }

        private void ShowLaneMenu(MouseEventArgs e)
        {
            Tracker t = LaneAt(e.Y);
            if (t == null || e.X < LabelWidth)
                return;

            if (t != selected)
                TrackerSelected?.Invoke(t);

            TrackerSection under = t.SectionAt(XToFrame(e.X));
            TrackerSection atPlayhead = t.SectionAt(currentFrame);

            var menu = new ContextMenuStrip();

            var split = menu.Items.Add("Split block at playhead");
            split.Enabled = atPlayhead != null && currentFrame > atPlayhead.Start;
            split.Click += (s, a) => SplitRequested?.Invoke(t);

            var del = menu.Items.Add("Delete this block");
            del.Enabled = under != null;
            del.Click += (s, a) => DeleteBlockRequested?.Invoke(t, under);

            menu.Closed += (s, a) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, e.Location);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Right && !ReadOnly && totalFrames > 0)
            {
                ShowLaneMenu(e);
                return;
            }

            if (e.Button != MouseButtons.Left || totalFrames <= 0)
                return;

            if (e.Y < RulerHeight)
            {
                if (e.X >= LabelWidth)
                {
                    drag = DragMode.Scrub;
                    Request(XToFrame(e.X));
                }
                return;
            }

            Tracker t = LaneAt(e.Y);
            if (t == null) return;

            if (t != selected)
                TrackerSelected?.Invoke(t);

            if (e.X < LabelWidth)
            {
                if (e.X < 22 && !ReadOnly)
                {
                    t.Enabled = !t.Enabled;
                    TrackerChanged?.Invoke();
                    Invalidate();
                    EditCompleted?.Invoke("Toggle region");
                }
                return;
            }

            if (!ReadOnly && FindGrip(t, e.X, out TrackerSection gripSec, out DragMode gripMode))
            {
                drag = gripMode;
                dragTracker = t;
                dragSection = gripSec;
                return;
            }

            drag = DragMode.Scrub;

            long frame = XToFrame(e.X);
            float best = 7f;
            foreach (var kv in t.Frames)
            {
                if (kv.Value.Lost || kv.Value.Source != KeyframeSource.Manual) continue;
                if (!t.InAnySection(kv.Key)) continue;

                float d = Math.Abs(e.X - FrameToX(kv.Key + 0.5));
                if (d <= best) { best = d; frame = kv.Key; }
            }

            Request(frame);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (totalFrames <= 0) return;

            if (drag == DragMode.Scrub)
            {
                Request(XToFrame(e.X));
                return;
            }

            if ((drag == DragMode.Start || drag == DragMode.End) &&
     dragTracker != null && dragSection != null)
            {
                var secs = dragTracker.Sections;
                int idx = secs.IndexOf(dragSection);

                if (drag == DragMode.Start)
                {
                    long minStart = idx > 0 ? secs[idx - 1].End + 1 : 0;
                    dragSection.Start = Math.Max(minStart,
                        Math.Min(XToBoundary(e.X), dragSection.End));
                }
                else
                {
                    long maxEnd = idx < secs.Count - 1 ? secs[idx + 1].Start - 1 : totalFrames - 1;
                    dragSection.End = Math.Max(dragSection.Start,
                        Math.Min(XToBoundary(e.X) - 1, maxEnd));
                }

                dragTracker.SyncExtent();
                Invalidate();
                TrackerChanged?.Invoke();
                return;
            }

            Tracker t = LaneAt(e.Y);
            Cursor = (t != null && e.X >= LabelWidth && !ReadOnly &&
                      FindGrip(t, e.X, out _, out _))
                ? Cursors.SizeWE : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            bool resized = drag == DragMode.Start || drag == DragMode.End;

            drag = DragMode.None;
            dragTracker = null;
            dragSection = null;

            if (resized)
                EditCompleted?.Invoke("Resize block");
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);

            if (e.Y < RulerHeight)
            {
                fitAll = true;
                Refit();
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            if (totalFrames <= 0) return;

            if ((ModifierKeys & Keys.Control) != 0)
            {
                double anchor = (e.X - LabelWidth) / pixelsPerFrame + firstVisible;
                pixelsPerFrame *= e.Delta > 0 ? 1.25 : 0.8;
                pixelsPerFrame = Math.Min(40, pixelsPerFrame);
                fitAll = false;
                firstVisible = anchor - (e.X - LabelWidth) / pixelsPerFrame;
                ClampScroll();
            }
            else if ((ModifierKeys & Keys.Shift) != 0)
            {
                firstVisible -= Math.Sign(e.Delta) * 60 / pixelsPerFrame;
                ClampScroll();
            }
            else
            {
                scrollY -= Math.Sign(e.Delta) * LaneHeight;
                ClampScrollY();
            }

            Invalidate();
        }
    }
}