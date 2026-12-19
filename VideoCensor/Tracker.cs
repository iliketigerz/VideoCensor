using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using static VideoCensor.TrackerRegion;

namespace VideoCensor
{
    public enum RegionShape { Rectangle, Ellipse, Polygon }
    public enum KeyframeSource { Manual, Tracked }

    // Always in VIDEO pixel coordinates
    public struct TrackerRegion
    {
        public float CenterX { get; set; }
        public float CenterY { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
        public float Rotation { get; set; }   // degrees, clockwise
        public RegionShape Shape { get; set; }

        public enum RegionKind { Tracked, Fixed }

        public static TrackerRegion FromRect(float x, float y, float w, float h) =>
            new TrackerRegion
            {
                CenterX = x + w / 2f,
                CenterY = y + h / 2f,
                Width = w,
                Height = h
            };

        public bool Contains(System.Drawing.PointF p)
        {
            double r = -Rotation * Math.PI / 180.0;
            float dx = p.X - CenterX, dy = p.Y - CenterY;
            float lx = (float)(dx * Math.Cos(r) - dy * Math.Sin(r));
            float ly = (float)(dx * Math.Sin(r) + dy * Math.Cos(r));
            return Math.Abs(lx) <= Width / 2f && Math.Abs(ly) <= Height / 2f;
        }

        public System.Drawing.PointF[] GetCorners()
        {
            double r = Rotation * Math.PI / 180.0;
            float cos = (float)Math.Cos(r), sin = (float)Math.Sin(r);
            float hw = Width / 2f, hh = Height / 2f;

            float[] lx = { -hw, hw, hw, -hw };
            float[] ly = { -hh, -hh, hh, hh };
            var result = new System.Drawing.PointF[4];

            for (int i = 0; i < 4; i++)
                result[i] = new System.Drawing.PointF(
                    CenterX + lx[i] * cos - ly[i] * sin,
                    CenterY + lx[i] * sin + ly[i] * cos);

            return result;
        }
    }

    // One frame of data. Manual = a seed placed by the user.
    // Tracked = produced by the tracking engine. Lost = tracking failed here.
    public class TrackerFrame
    {
        public TrackerRegion Region { get; set; }
        public KeyframeSource Source { get; set; }
        public bool Lost { get; set; }
    }

    public class TrackerSection
    {
        public long Start { get; set; }
        public long End { get; set; }
    }

    public class Tracker
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool Enabled { get; set; } = true;
        public long StartFrame { get; set; }
        public long EndFrame { get; set; }
        public int ColorArgb { get; set; } = System.Drawing.Color.Lime.ToArgb();

        public bool TrackRotation { get; set; }   // off by default
        public bool TrackScale { get; set; }      // off by default

        public List<EffectLayer> Effects { get; set; } = new List<EffectLayer>();

        public TrackingSettings Tracking { get; set; } = new TrackingSettings();

        // Blocks on the timeline, kept sorted. StartFrame/EndFrame remain as the overall extent.
        public List<TrackerSection> Sections { get; set; } = new List<TrackerSection>();

        public ColourTrackingSettings ColourTrack { get; set; } = new ColourTrackingSettings();

        public int MergeGroup { get; set; }      // 0 = not merged; regions sharing a number are merged

        public RegionKind Kind { get; set; } = RegionKind.Tracked;

        // Frame number -> data for that frame. Frames with no entry
        // hold whatever the nearest earlier entry says.
        public Dictionary<long, TrackerFrame> Frames { get; set; } =
            new Dictionary<long, TrackerFrame>();

        [JsonIgnore]
        public System.Drawing.Color Color
        {
            get => System.Drawing.Color.FromArgb(ColorArgb);
            set => ColorArgb = value.ToArgb();
        }

        public bool IsActiveAt(long frame) { return Enabled && SectionAt(frame) != null; }

        // True if this exact frame has its own seed/tracked/lost entry
        public bool HasDataAt(long frame) => Frames.ContainsKey(frame);


        // Null if inactive, before any data in this block, or in a lost gap
        public TrackerRegion? GetRegionAt(long frame)
        {
            if (Kind == RegionKind.Fixed) return FixedRegionAt(frame);
            TrackerSection sec = Enabled ? SectionAt(frame) : null;
            if (sec == null || Frames.Count == 0)
                return null;

            for (long f = frame; f >= sec.Start; f--)
            {
                if (Frames.TryGetValue(f, out TrackerFrame data))
                    return data.Lost ? (TrackerRegion?)null : data.Region;
            }

            return null;
        }

        // For drawing and editing: a lost frame still returns where tracking stopped
        public TrackerRegion? GetDisplayRegionAt(long frame)
        {
            if (Kind == RegionKind.Fixed) return FixedRegionAt(frame);
            TrackerSection sec = Enabled ? SectionAt(frame) : null;
            if (sec == null || Frames.Count == 0)
                return null;

            for (long f = frame; f >= sec.Start; f--)
            {
                if (Frames.TryGetValue(f, out TrackerFrame data))
                {
                    if (data.Lost && data.Region.Width <= 0)
                        return null;
                    return data.Region;
                }
            }

            return null;
        }

        // Sorts and merges overlapping blocks (and touching ones if asked)
        public void Normalize(bool mergeTouching)
        {
            Sections.Sort((a, b) => a.Start.CompareTo(b.Start));

            int i = 0;
            while (i < Sections.Count - 1)
            {
                TrackerSection a = Sections[i], b = Sections[i + 1];
                if (b.Start <= a.End + (mergeTouching ? 1 : 0))
                {
                    a.End = Math.Max(a.End, b.End);
                    Sections.RemoveAt(i + 1);
                }
                else
                    i++;
            }

            SyncExtent();
        }

        // Loading: builds one block from StartFrame/EndFrame for projects saved before sections
        public void EnsureSections()
        {
            if (Sections == null) Sections = new List<TrackerSection>();
            Sections.RemoveAll(s => s == null || s.End < s.Start);

            if (Sections.Count == 0 && EndFrame >= StartFrame)
                Sections.Add(new TrackerSection { Start = StartFrame, End = EndFrame });

            Normalize(false);
        }

        // A new block starting at 'frame' (which must be outside every block)
        public TrackerSection AddSectionAt(long frame, long videoLast)
        {
            long end = videoLast;
            foreach (TrackerSection s in Sections)
                if (s.Start > frame && s.Start - 1 < end)
                    end = s.Start - 1;

            var sec = new TrackerSection { Start = frame, End = Math.Max(frame, end) };
            Sections.Add(sec);
            Normalize(false);
            return sec;
        }

        // Tracking output: grow the block that contains 'from' so it includes 'frame'
        public void ExtendSectionFrom(long from, long frame)
        {
            TrackerSection s = SectionAt(from);
            if (s == null)
            {
                s = new TrackerSection { Start = from, End = from };
                Sections.Add(s);
            }

            bool grew = false;
            if (frame > s.End) { s.End = frame; grew = true; }
            if (frame < s.Start) { s.Start = frame; grew = true; }

            if (grew || Sections.Count > 0 && s.Start == s.End)
                Normalize(true);
        }

        public void SyncExtent()
        {
            if (Sections.Count == 0) return;
            StartFrame = Sections[0].Start;
            EndFrame = Sections.Max(s => s.End);
        }

        // True only if this exact frame holds real tracked or manual data
        // Tracked: a frame with real data. Fixed: any frame inside a block that has a region.
        public bool IsSolidAt(long frame)
        {
            if (Kind == RegionKind.Fixed)
                return GetRegionAt(frame).HasValue;

            return Frames.TryGetValue(frame, out TrackerFrame d) && !d.Lost;
        }

        // Used for manual edits now, and for tracker output later
        public void SetKeyframe(long frame, TrackerRegion region, KeyframeSource source)
        {
            Frames[frame] = new TrackerFrame
            {
                Region = region,
                Source = source,
                Lost = false
            };
        }

        // Marks frames first..last as lost. 'held' is the last good region, kept so the
        // UI can still show and edit something there. Manual seeds are never overwritten.
        public void MarkLostRange(long first, long last, TrackerRegion? held = null)
        {
            for (long f = first; f <= last; f++)
            {
                if (Frames.TryGetValue(f, out TrackerFrame existing) &&
                    existing.Source == KeyframeSource.Manual && !existing.Lost)
                    continue;

                Frames[f] = new TrackerFrame
                {
                    Region = held ?? default(TrackerRegion),
                    Source = KeyframeSource.Tracked,
                    Lost = true
                };
            }
        }

        public TrackerSection SectionAt(long frame)
        {
            foreach (TrackerSection s in Sections)
                if (frame >= s.Start && frame <= s.End)
                    return s;
            return null;
        }

        public bool InAnySection(long frame) { return SectionAt(frame) != null; }

        // Cuts the block containing 'frame' so a new block starts at 'frame'
        public bool SplitSectionAt(long frame)
        {
            TrackerSection sec = SectionAt(frame);
            if (sec == null || frame <= sec.Start)
                return false;

            TrackerFrame source = null;
            for (long f = frame; f >= sec.Start; f--)
            {
                if (Frames.TryGetValue(f, out TrackerFrame d)) { source = d; break; }
            }

            if (source == null)
                return false;

            if (!Frames.ContainsKey(frame))
            {
                TrackerRegion? fixedHere = Kind == RegionKind.Fixed ? GetRegionAt(frame) : null;

                if (fixedHere.HasValue)
                    Frames[frame] = new TrackerFrame
                    {
                        Region = fixedHere.Value,
                        Source = KeyframeSource.Manual,
                        Lost = false
                    };
                else
                    Frames[frame] = source.Lost
                        ? new TrackerFrame { Region = source.Region, Source = KeyframeSource.Tracked, Lost = true }
                        : new TrackerFrame { Region = source.Region, Source = KeyframeSource.Manual, Lost = false };
            }

            int i = Sections.IndexOf(sec);
            var right = new TrackerSection { Start = frame, End = sec.End };
            sec.End = frame - 1;
            Sections.Insert(i + 1, right);

            SyncExtent();
            return true;
        }

        // Removes the block and the frame data stored inside it
        public void DeleteSection(TrackerSection sec)
        {
            foreach (long k in Frames.Keys.Where(k => k >= sec.Start && k <= sec.End).ToList())
                Frames.Remove(k);

            Sections.Remove(sec);
            SyncExtent();
        }

        // Fixed regions only obey manual keyframes (tracked data and lost markers are ignored)
        private TrackerRegion? FixedRegionAt(long frame)
        {
            TrackerSection sec = Enabled ? SectionAt(frame) : null;
            if (sec == null)
                return null;

            for (long f = frame; f >= sec.Start; f--)
            {
                if (Frames.TryGetValue(f, out TrackerFrame d) &&
                    !d.Lost && d.Source == KeyframeSource.Manual)
                    return d.Region;
            }

            // Nothing manual earlier in the block: use the earliest real data in it
            TrackerFrame best = null;
            long bestKey = long.MaxValue;
            bool bestManual = false;

            foreach (var kv in Frames)
            {
                if (kv.Key < sec.Start || kv.Key > sec.End || kv.Value.Lost) continue;

                bool manual = kv.Value.Source == KeyframeSource.Manual;
                if (best == null || (manual && !bestManual) ||
                    (manual == bestManual && kv.Key < bestKey))
                {
                    best = kv.Value;
                    bestKey = kv.Key;
                    bestManual = manual;
                }
            }

            return best != null ? (TrackerRegion?)best.Region : null;
        }



    }
}