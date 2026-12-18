using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VideoCensor
{
    public class TrackingSettingsDialog : Form
    {
        private const int RowWidth = 385;

        private readonly TrackingSettings work;
        private readonly List<Action> refreshers = new List<Action>();
        private readonly List<TrackBar> anchorSliders = new List<TrackBar>();
        private readonly Panel body;
        private CheckBox anchorCheck;
        private int y = 6;

        // The edited copy. Only meaningful when the dialog returned OK.
        public TrackingSettings Result { get { return work; } }

        public TrackingSettingsDialog(TrackingSettings current, string trackerName)
        {
            work = current.Clone();

            Text = "Tracking settings - " + trackerName;
            ClientSize = new Size(440, 640);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var top = new Panel { Dock = DockStyle.Top, Height = 42 };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46 };

            // Fill control first, docked panels after
            Controls.Add(body);
            Controls.Add(top);
            Controls.Add(bottom);

            // ---- top: preset loader ----
            top.Controls.Add(new Label
            {
                Text = "Load preset:",
                AutoSize = true,
                Location = new Point(12, 13)
            });

            var presetCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(95, 10),
                Width = 140
            };
            presetCombo.Items.AddRange(new object[] { "Strict", "Normal", "Tolerant" });
            presetCombo.SelectedIndex = -1;
            presetCombo.SelectedIndexChanged += (s, e) =>
            {
                int idx = presetCombo.SelectedIndex;
                if (idx < 0) return;

                TrackingSettings p = TrackingSettings.FromPreset((TrackingPreset)idx);
                CopyValues(p);
                foreach (Action r in refreshers) r();

                presetCombo.SelectedIndex = -1;   // it's a loader, not a state
            };
            top.Controls.Add(presetCombo);

            // ---- bottom: buttons ----
            var ok = new Button
            {
                Text = "OK",
                DialogResult = DialogResult.OK,
                Location = new Point(255, 9),
                Size = new Size(80, 28)
            };
            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(345, 9),
                Size = new Size(80, 28)
            };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            // ---- sliders ----
            AddHeading("Finding the target");

            AddRow("Minimum points",
                "Fewest points that must be followed to trust a frame. Lower copes with plain areas but may follow noise.",
                2, 30, () => work.MinPoints, v => work.MinPoints = v, v => v.ToString());

            AddRow("Minimum agreement",
                "Share of the points that must move together. Lower is more forgiving.",
                5, 90, () => (int)Math.Round(work.MinInlierRatio * 100),
                v => work.MinInlierRatio = v / 100.0, v => v + "%");

            AddRow("Feature points",
                "How many points are sampled inside the box. More is steadier but slower.",
                20, 400, () => work.MaxCorners, v => work.MaxCorners = v, v => v.ToString());

            AddRow("Sampled area",
                "Share of the box (from the centre) used for points. Lower stops edges and background dragging the box.",
                30, 100, () => work.FeatureAreaPercent, v => work.FeatureAreaPercent = v,
                v => v + "%");

            AddHeading("Checking each step");

            AddRow("Trace-back error",
                "How closely a point must return to its start when followed backwards. Lower is stricter.",
                5, 100, () => (int)Math.Round(work.MaxForwardBackwardError * 10),
                v => work.MaxForwardBackwardError = v / 10.0,
                v => (v / 10.0).ToString("0.0") + " px");

            AddRow("Motion spread",
                "How far a point may differ from the median motion (translation-only mode).",
                10, 100, () => (int)Math.Round(work.MaxFlowSpread * 10),
                v => work.MaxFlowSpread = v / 10.0,
                v => (v / 10.0).ToString("0.0") + " px");

            AddHeading("Losing and recovering");

            AddRow("Patience",
                "Failed frames allowed before the target counts as lost. Skipped frames hold the last good position.",
                0, 30, () => work.MaxMissedFrames, v => work.MaxMissedFrames = v,
                v => v + (v == 1 ? " frame" : " frames"));

            AddHeading("Seed anchor");

            anchorCheck = new CheckBox
            {
                Text = "Use seed anchor (translation-only mode)",
                AutoSize = true,
                Location = new Point(10, y),
                Checked = work.UseAnchor
            };
            anchorCheck.CheckedChanged += (s, e) =>
            {
                work.UseAnchor = anchorCheck.Checked;
                foreach (TrackBar t in anchorSliders) t.Enabled = work.UseAnchor;
            };
            refreshers.Add(() => anchorCheck.Checked = work.UseAnchor);
            body.Controls.Add(anchorCheck);
            y += 24;

            body.Controls.Add(new Label
            {
                Text = "Compares each frame with the original seed to cancel slow drift.",
                ForeColor = SystemColors.GrayText,
                Location = new Point(10, y),
                Size = new Size(RowWidth, 18)
            });
            y += 26;

            anchorSliders.Add(AddRow("Anchor strength",
                "How firmly the box is pulled back towards the seed match each frame.",
                5, 100, () => work.AnchorStrengthPercent, v => work.AnchorStrengthPercent = v,
                v => v + "%"));

            anchorSliders.Add(AddRow("Anchor match needed",
                "How closely the area must still resemble the seed before the anchor is used. Higher is safer.",
                30, 95, () => work.AnchorMatchPercent, v => work.AnchorMatchPercent = v,
                v => v + "%"));

            foreach (TrackBar t in anchorSliders) t.Enabled = work.UseAnchor;

            AddHeading("Rotation and scale limits");

            AddRow("Scale change per frame",
                "Largest size change accepted in one frame. Only used when Track scale is ticked.",
                1, 20, () => (int)Math.Round(work.MaxScaleStepPercent),
                v => work.MaxScaleStepPercent = v, v => v + "%");

            AddRow("Rotation per frame",
                "Largest turn accepted in one frame. Only used when Track rotation is ticked.",
                1, 45, () => (int)Math.Round(work.MaxRotationStepDegrees),
                v => work.MaxRotationStepDegrees = v, v => v + "\u00B0");
        }

        private void CopyValues(TrackingSettings p)
        {
            work.MinPoints = p.MinPoints;
            work.MinInlierRatio = p.MinInlierRatio;
            work.MaxMissedFrames = p.MaxMissedFrames;
            work.MaxForwardBackwardError = p.MaxForwardBackwardError;
            work.MaxFlowSpread = p.MaxFlowSpread;
            work.MaxCorners = p.MaxCorners;
            work.FeatureAreaPercent = p.FeatureAreaPercent;
            work.UseAnchor = p.UseAnchor;
            work.AnchorStrengthPercent = p.AnchorStrengthPercent;
            work.AnchorMatchPercent = p.AnchorMatchPercent;
            work.MaxScaleStepPercent = p.MaxScaleStepPercent;
            work.MaxRotationStepDegrees = p.MaxRotationStepDegrees;
        }

        private void AddHeading(string text)
        {
            y += 6;
            body.Controls.Add(new Label
            {
                Text = text,
                Font = new Font(Font, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(10, y)
            });
            y += 24;
        }

        private TrackBar AddRow(string title, string help, int min, int max,
            Func<int> get, Action<int> set, Func<int, string> fmt)
        {
            var label = new Label
            {
                AutoSize = false,
                Location = new Point(10, y),
                Size = new Size(RowWidth, 18)
            };

            var slider = new TrackBar
            {
                Location = new Point(5, y + 18),
                Width = RowWidth,
                Height = 30,
                TickStyle = TickStyle.None,
                Minimum = min,
                Maximum = max
            };

            var hint = new Label
            {
                Text = help,
                ForeColor = SystemColors.GrayText,
                Location = new Point(10, y + 48),
                Size = new Size(RowWidth, 30)
            };

            Action refresh = () =>
            {
                slider.Value = Math.Max(min, Math.Min(max, get()));
                label.Text = title + ": " + fmt(slider.Value);
            };

            // Only user movement writes back, so opening and pressing OK never alters a value
            slider.Scroll += (s, e) =>
            {
                set(slider.Value);
                label.Text = title + ": " + fmt(slider.Value);
            };

            refresh();
            refreshers.Add(refresh);

            body.Controls.Add(label);
            body.Controls.Add(slider);
            body.Controls.Add(hint);
            y += 84;

            return slider;
        }
    }
}