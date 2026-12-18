using System;

namespace VideoCensor
{
    public enum TrackingPreset { Strict, Normal, Tolerant, Custom }

    // Every property has a default so older project files load unchanged
    public class TrackingSettings
    {
        public TrackingPreset Preset { get; set; } = TrackingPreset.Normal;

        public int MinPoints { get; set; } = 4;
        public double MinInlierRatio { get; set; } = 0.25;
        public int MaxMissedFrames { get; set; } = 5;
        public double MaxForwardBackwardError { get; set; } = 2.0;
        public double MaxFlowSpread { get; set; } = 3.0;
        public int MaxCorners { get; set; } = 150;
        public int FeatureAreaPercent { get; set; } = 85;
        public bool UseAnchor { get; set; } = true;
        public int AnchorStrengthPercent { get; set; } = 30;
        public int AnchorMatchPercent { get; set; } = 70;
        public double MaxScaleStepPercent { get; set; } = 5;
        public double MaxRotationStepDegrees { get; set; } = 8;

        public TrackingSettings Clone()
        {
            return (TrackingSettings)MemberwiseClone();
        }

        public static TrackingSettings FromPreset(TrackingPreset preset)
        {
            var s = new TrackingSettings { Preset = preset };

            switch (preset)
            {
                case TrackingPreset.Strict:
                    s.MinPoints = 6;
                    s.MinInlierRatio = 0.4;
                    s.MaxMissedFrames = 3;
                    s.MaxForwardBackwardError = 1.5;
                    s.MaxFlowSpread = 2.0;
                    break;

                case TrackingPreset.Tolerant:
                    s.MinPoints = 3;
                    s.MinInlierRatio = 0.2;
                    s.MaxMissedFrames = 10;
                    s.MaxForwardBackwardError = 3.0;
                    s.MaxFlowSpread = 4.0;
                    break;
            }

            return s;
        }

        // Compares the values only, ignoring the Preset label
        public bool SameValues(TrackingSettings o)
        {
            return MinPoints == o.MinPoints
                && Math.Abs(MinInlierRatio - o.MinInlierRatio) < 1e-6
                && MaxMissedFrames == o.MaxMissedFrames
                && Math.Abs(MaxForwardBackwardError - o.MaxForwardBackwardError) < 1e-6
                && Math.Abs(MaxFlowSpread - o.MaxFlowSpread) < 1e-6
                && MaxCorners == o.MaxCorners
                && FeatureAreaPercent == o.FeatureAreaPercent
                && UseAnchor == o.UseAnchor
                && AnchorStrengthPercent == o.AnchorStrengthPercent
                && AnchorMatchPercent == o.AnchorMatchPercent
                && Math.Abs(MaxScaleStepPercent - o.MaxScaleStepPercent) < 1e-6
                && Math.Abs(MaxRotationStepDegrees - o.MaxRotationStepDegrees) < 1e-6;
        }

        // The preset these values match, or Custom
        public TrackingPreset DetectPreset()
        {
            foreach (TrackingPreset p in new[]
                { TrackingPreset.Strict, TrackingPreset.Normal, TrackingPreset.Tolerant })
            {
                if (SameValues(FromPreset(p)))
                    return p;
            }

            return TrackingPreset.Custom;
        }

        // Keeps hand-edited or corrupt project values within sane limits
        public void Sanitise()
        {
            MinPoints = Math.Clamp(MinPoints, 2, 100);
            MinInlierRatio = Math.Clamp(MinInlierRatio, 0.05, 1.0);
            MaxMissedFrames = Math.Clamp(MaxMissedFrames, 0, 100);
            MaxForwardBackwardError = Math.Clamp(MaxForwardBackwardError, 0.1, 20.0);
            MaxFlowSpread = Math.Clamp(MaxFlowSpread, 0.5, 20.0);
            MaxCorners = Math.Clamp(MaxCorners, 20, 1000);
            FeatureAreaPercent = Math.Clamp(FeatureAreaPercent, 20, 100);
            AnchorStrengthPercent = Math.Clamp(AnchorStrengthPercent, 0, 100);
            AnchorMatchPercent = Math.Clamp(AnchorMatchPercent, 30, 99);
            MaxScaleStepPercent = Math.Clamp(MaxScaleStepPercent, 0.5, 50.0);
            MaxRotationStepDegrees = Math.Clamp(MaxRotationStepDegrees, 0.5, 90.0);
        }
    }
}