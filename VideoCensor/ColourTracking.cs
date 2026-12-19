using System;
using System.Collections.Generic;
using System.Linq;

namespace VideoCensor
{
    public enum ColourTrackMode { Off, FollowColour, ColourBlob }

    public class ColourTrackingSettings
    {
        public ColourTrackMode Mode { get; set; } = ColourTrackMode.Off;

        // Exclude = false: colour to follow.  Exclude = true: colour to ignore (background)
        public List<MaskRule> Rules { get; set; } = new List<MaskRule>();

        // Blob mode: lost when the matching patch shrinks below this share of its seed size
        public int MinBlobPercent { get; set; } = 30;

        public bool FitToColour { get; set; }

        public ColourTrackingSettings Clone()
        {
            return new ColourTrackingSettings
            {
                Mode = Mode,
                MinBlobPercent = MinBlobPercent,
                FitToColour = FitToColour,
                Rules = Rules.Select(r => new MaskRule
                {
                    ColorArgb = r.ColorArgb,
                    Tolerance = r.Tolerance,
                    Exclude = r.Exclude
                }).ToList()
            };
        }

        public void Sanitise()
        {
            if (Rules == null) Rules = new List<MaskRule>();
            Rules.RemoveAll(r => r == null);

            foreach (MaskRule r in Rules)
                r.Tolerance = Math.Clamp(r.Tolerance, 0.5, 40.0);

            MinBlobPercent = Math.Clamp(MinBlobPercent, 5, 90);
        }
    }
}