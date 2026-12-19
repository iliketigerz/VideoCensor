using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VideoCensor
{
    public class TrackingSettingsDialog : Form
    {
        private const int RowWidth = 400;
        private const int ColumnStep = 420;
        private int colX;
        private CheckBox resumeCheck, holdCheck;
        private CheckBox keepCheck;
        private readonly List<TrackBar> resumeSliders = new List<TrackBar>();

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
            ClientSize = new Size(1290, 800);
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
                Location = new Point(1100, 9),
                Size = new Size(80, 28)
            };
            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(1190, 9),
                Size = new Size(80, 28)
            };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            // ---- sliders ----
            AddHeading("Finding the target");

            AddRow("Minimum points",
                "How many tracking points must survive each frame. Too low and the box may follow noise. Too high and plain, smooth objects get lost.",
                2, 30, () => work.MinPoints, v => work.MinPoints = v, v => v.ToString());

            AddRow("Minimum agreement",
                "How many of those points must move the same way. Raise it to reject frames where something else is moving. Lower it for objects that stretch or deform.",
                5, 90, () => (int)Math.Round(work.MinInlierRatio * 100),
                v => work.MinInlierRatio = v / 100.0, v => v + "%");

            AddRow("Feature points",
                "How many points are picked inside the box to follow. More points are steadier but slower.",
                20, 400, () => work.MaxCorners, v => work.MaxCorners = v, v => v.ToString());

            AddRow("Sampled area",
                "How much of the box, measured from its centre, is used to pick points. Lower values ignore the edges, so background near the border can't drag the box.",
                30, 100, () => work.FeatureAreaPercent, v => work.FeatureAreaPercent = v,
                v => v + "%");

            AddHeading("Fast movement");

            AddRow("Search distance",
                "How far around each point the tracker looks on every frame, in pixels. Raise it for fast or jumpy movement. Larger values are slower.",
                11, 151, () => work.SearchWindow, v => work.SearchWindow = v, v => v + " px");

            AddRow("Search depth",
                "Extra zoomed-out passes used to catch big jumps. Each level roughly doubles how far something can move in one frame.",
                1, 8, () => work.PyramidLevels, v => work.PyramidLevels = v,
                v => v + (v == 1 ? " level" : " levels"));

            NewColumn();

            AddHeading("Checking each step");

            AddRow("Trace-back error",
                "Each point is followed forward and then back again. If it doesn't return near its start, it is thrown out. Higher values let shaky points through.",
                5, 200, () => (int)Math.Round(work.MaxForwardBackwardError * 10),
                v => work.MaxForwardBackwardError = v / 10.0,
                v => (v / 10.0).ToString("0.0") + " px");

            AddRow("Motion spread",
                "How far one point's movement may differ from the typical movement before it is thrown out. Raise it for hand-animated or stylised footage where parts move differently.",
                10, 500, () => (int)Math.Round(work.MaxFlowSpread * 10),
                v => work.MaxFlowSpread = v / 10.0,
                v => (v / 10.0).ToString("0.0") + " px");

            AddHeading("Losing and recovering");

            AddRow("Patience",
                "How many bad frames in a row are allowed before the target counts as lost. Skipped frames hold the last good position.",
                0, 30, () => work.MaxMissedFrames, v => work.MaxMissedFrames = v,
                v => v + (v == 1 ? " frame" : " frames"));

            AddHeading("Rotation and size limits");

            AddRow("Size change per frame",
                "Largest size change accepted in one frame. Only used when Follow size changes is ticked.",
                1, 20, () => (int)Math.Round(work.MaxScaleStepPercent),
                v => work.MaxScaleStepPercent = v, v => v + "%");

            AddRow("Rotation per frame",
                "Largest turn accepted in one frame. Only used when Follow rotation is ticked.",
                1, 45, () => (int)Math.Round(work.MaxRotationStepDegrees),
                v => work.MaxRotationStepDegrees = v, v => v + "\u00B0");

            NewColumn();

            AddHeading("Resume after loss");

            resumeCheck = new CheckBox
            {
                Text = "Keep searching when the target is lost",
                AutoSize = true,
                Location = new Point(colX + 10, y),
                Checked = work.ResumeSearch
            };
            resumeCheck.CheckedChanged += (s, e) =>
            {
                work.ResumeSearch = resumeCheck.Checked;
                UpdateResumeEnabled();
            };
            body.Controls.Add(resumeCheck);
            y += 24;

            body.Controls.Add(new Label
            {
                Text = "For objects that are hidden and then reappear. Once the patience above runs out, " +
                       "every frame is checked for the object's last known appearance, and tracking " +
                       "carries on when it comes back.",
                ForeColor = SystemColors.GrayText,
                Location = new Point(colX + 10, y),
                Size = new Size(RowWidth, 52)
            });
            y += 56;

            holdCheck = new CheckBox
            {
                Text = "Keep censoring at the last position while it is hidden",
                AutoSize = false,
                Location = new Point(colX + 10, y),
                Size = new Size(RowWidth, 36),
                Checked = work.ResumeHoldGap
            };
            holdCheck.CheckedChanged += (s, e) => work.ResumeHoldGap = holdCheck.Checked;
            body.Controls.Add(holdCheck);
            y += 42;

            keepCheck = new CheckBox
            {
                Text = "Don't overwrite existing tracking: while searching, skip over frames that " +
           "already have tracking and carry on from the end of them",
                AutoSize = false,
                Location = new Point(colX + 10, y),
                Size = new Size(RowWidth, 52),
                Checked = work.ResumeKeepExisting
            };
            keepCheck.CheckedChanged += (s, e) => work.ResumeKeepExisting = keepCheck.Checked;
            body.Controls.Add(keepCheck);
            y += 58;

            resumeSliders.Add(AddRow("Give up after",
                "How many frames to keep searching before the target is finally counted as lost.",
                10, 600, () => work.ResumeMaxFrames, v => work.ResumeMaxFrames = v,
                v => v + " frames"));

            resumeSliders.Add(AddRow("Match needed",
                "How closely something must look like the object's last appearance to count as it coming back. Higher avoids false matches but may miss it.",
                40, 95, () => work.ResumeMatchPercent, v => work.ResumeMatchPercent = v,
                v => v + "%"));

            UpdateResumeEnabled();

            AddHeading("Seed anchor");

            anchorCheck = new CheckBox
            {
                Text = "Use seed anchor (when not following rotation or size)",
                AutoSize = true,
                Location = new Point(colX + 10, y),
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
                Text = "Compares each frame with the original starting picture to cancel slow sliding. Not used with colour tracking.",
                ForeColor = SystemColors.GrayText,
                Location = new Point(colX + 10, y),
                Size = new Size(RowWidth, 34)
            });
            y += 40;

            anchorSliders.Add(AddRow("Anchor strength",
                "How firmly the box is pulled back towards the original match each frame.",
                5, 100, () => work.AnchorStrengthPercent, v => work.AnchorStrengthPercent = v,
                v => v + "%"));

            anchorSliders.Add(AddRow("Anchor match needed",
                "How closely the area must still look like the original before the anchor is used. Higher is safer.",
                30, 95, () => work.AnchorMatchPercent, v => work.AnchorMatchPercent = v,
                v => v + "%"));

            foreach (TrackBar t in anchorSliders) t.Enabled = work.UseAnchor;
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
            work.SearchWindow = p.SearchWindow;
            work.PyramidLevels = p.PyramidLevels;
        }

        private void NewColumn()
        {
            colX += ColumnStep;
            y = 6;
        }

        private void UpdateResumeEnabled()
        {
            foreach (TrackBar t in resumeSliders) t.Enabled = work.ResumeSearch;
            holdCheck.Enabled = work.ResumeSearch;
            keepCheck.Enabled = work.ResumeSearch;
        }

        private void AddHeading(string text)
        {
            y += 6;
            body.Controls.Add(new Label
            {
                Text = text,
                Font = new Font(Font, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(colX + 10, y)
            });
            y += 24;
        }

        private TrackBar AddRow(string title, string help, int min, int max,
            Func<int> get, Action<int> set, Func<int, string> fmt)
        {
            var label = new Label
            {
                AutoSize = false,
                Location = new Point(colX + 10, y),
                Size = new Size(RowWidth, 18)
            };

            var slider = new TrackBar
            {
                AutoSize = false,
                Location = new Point(colX + 5, y + 18),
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
                Location = new Point(colX + 10, y + 50),
                Size = new Size(RowWidth, 48)
            };

            Action refresh = () =>
            {
                slider.Value = Math.Max(min, Math.Min(max, get()));
                label.Text = title + ": " + fmt(slider.Value);
            };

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
            y += 104;

            return slider;
        }


    }
}