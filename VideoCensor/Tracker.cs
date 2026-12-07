using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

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

        public bool IsActiveAt(long frame) =>
            Enabled && frame >= StartFrame && frame <= EndFrame;

        // True if this exact frame has its own seed/tracked/lost entry
        public bool HasDataAt(long frame) => Frames.ContainsKey(frame);

        // Null if inactive, before any data, or in a lost gap
        public TrackerRegion? GetRegionAt(long frame)
        {
            if (!IsActiveAt(frame) || Frames.Count == 0)
                return null;

            for (long f = frame; f >= StartFrame; f--)
            {
                if (Frames.TryGetValue(f, out TrackerFrame data))
                    return data.Lost ? (TrackerRegion?)null : data.Region;
            }

            return null;
        }

        // For editing and drawing: like GetRegionAt, but a lost frame still returns
        // the region where tracking stopped. Null if there is genuinely nothing to show.
        public TrackerRegion? GetDisplayRegionAt(long frame)
        {
            if (!IsActiveAt(frame) || Frames.Count == 0)
                return null;

            for (long f = frame; f >= StartFrame; f--)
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

        // True only if this exact frame holds real tracked or manual data
        public bool IsSolidAt(long frame) =>
            Frames.TryGetValue(frame, out TrackerFrame d) && !d.Lost;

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
    }
}