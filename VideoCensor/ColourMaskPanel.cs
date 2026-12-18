using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VideoCensor
{
    public class ColourMaskPanel : TableLayoutPanel
    {
        private EffectLayer fx;
        private bool updating;

        private readonly CheckBox enableCheck;
        private readonly ListBox list;
        private readonly FlowLayoutPanel buttonRow;
        private readonly Button addButton, pickButton, removeButton, changeColourButton;
        private readonly Label selectedLabel, toleranceLabel, growLabel;
        private readonly Label specksLabel;
        private readonly TrackBar specksSlider;
        private readonly ComboBox modeCombo;
        private readonly TrackBar toleranceSlider, growSlider;
        private readonly List<Control> maskControls = new List<Control>();
        private readonly List<Control> ruleControls = new List<Control>();

        // (undo label, continuous). Continuous edits are grouped into one undo step.
        public event Action<string, bool> Edited;
        public event Action PickRequested;

        private MaskRule Selected { get { return list.SelectedItem as MaskRule; } }

        public ColourMaskPanel()
        {
            ColumnCount = 1;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(0);
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var tips = new ToolTip();

            enableCheck = new CheckBox
            {
                Text = "Only affect certain colours",
                AutoSize = true,
                ForeColor = Color.White
            };

            list = new ListBox
            {
                Height = 96,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 22,
                IntegralHeight = false
            };

            addButton = new Button { Text = "Add colour...", Size = new Size(90, 26) };
            pickButton = new Button { Text = "Pick from video", Size = new Size(105, 26) };
            removeButton = new Button { Text = "Remove", Size = new Size(65, 26), Enabled = false };
            addButton.Margin = pickButton.Margin = removeButton.Margin = new Padding(2);

            buttonRow = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };
            buttonRow.Controls.Add(addButton);
            buttonRow.Controls.Add(pickButton);
            buttonRow.Controls.Add(removeButton);

            selectedLabel = new Label { AutoSize = true, ForeColor = Color.White };

            modeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White
            };
            modeCombo.Items.AddRange(new object[]
                { "Affect this colour", "Protect this colour (leave untouched)" });
            modeCombo.SelectedIndex = 0;

            toleranceLabel = new Label { AutoSize = true, ForeColor = Color.White };
            toleranceSlider = MakeSlider(1, 80);       // half-units: 0.5 to 40
            tips.SetToolTip(toleranceSlider,
                "Higher values also match shades that are more different from this colour. Each step is half a unit.");

            changeColourButton = new Button { Text = "Change colour...", Size = new Size(120, 26) };

            growLabel = new Label { AutoSize = true, ForeColor = Color.White };
            growSlider = MakeSlider(0, 40);
            tips.SetToolTip(growSlider,
                "Spreads the effect outward from the matching colours. Protected colours stay untouched.");

            specksLabel = new Label { AutoSize = true, ForeColor = Color.White };
            specksSlider = MakeSlider(0, 1000);
            tips.SetToolTip(specksSlider,
                "Ignores small isolated patches of matching colour. 0 turns this off.");

            AddRow(enableCheck, false, null);
            AddRow(list, true, maskControls);
            AddRow(buttonRow, false, maskControls);
            AddRow(selectedLabel, false, ruleControls);
            AddRow(modeCombo, true, ruleControls);
            AddRow(toleranceLabel, false, ruleControls);
            AddRow(toleranceSlider, true, ruleControls);
            AddRow(changeColourButton, false, ruleControls);
            AddRow(growLabel, false, maskControls);
            AddRow(growSlider, true, maskControls);
            AddRow(specksLabel, false, maskControls);
            AddRow(specksSlider, true, maskControls);

            list.DrawItem += DrawRule;
            list.SelectedIndexChanged += (s, e) =>
            {
                if (updating) return;
                updating = true;
                ShowRule();
                ApplyVisibility();
                updating = false;
            };

            enableCheck.CheckedChanged += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.UseColourMask = enableCheck.Checked;
                ApplyVisibility();
                Edited?.Invoke("Change colour mask", false);
            };

            addButton.Click += (s, e) =>
            {
                if (fx == null) return;
                using (var dlg = new ColourEntryDialog(Color.White))
                    if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                        AddColour(dlg.Result);
            };

            pickButton.Click += (s, e) => PickRequested?.Invoke();

            removeButton.Click += (s, e) =>
            {
                int i = list.SelectedIndex;
                if (fx == null || i < 0 || i >= fx.MaskRules.Count) return;

                fx.MaskRules.RemoveAt(i);

                updating = true;
                Reload(Math.Min(i, fx.MaskRules.Count - 1));
                ShowRule();
                ApplyVisibility();
                updating = false;

                Edited?.Invoke("Remove mask colour", false);
            };

            modeCombo.SelectedIndexChanged += (s, e) =>
            {
                MaskRule r = Selected;
                if (updating || r == null) return;
                r.Exclude = modeCombo.SelectedIndex == 1;
                list.Invalidate();
                Edited?.Invoke("Change colour rule", false);
            };

            toleranceSlider.Scroll += (s, e) =>
            {
                MaskRule r = Selected;
                if (updating || r == null) return;
                r.Tolerance = toleranceSlider.Value / 2.0;
                toleranceLabel.Text = "Tolerance: " + r.Tolerance.ToString("0.0");
                list.Invalidate();
                Edited?.Invoke("Change colour tolerance", true);
            };

            changeColourButton.Click += (s, e) =>
            {
                MaskRule r = Selected;
                if (r == null) return;

                using (var dlg = new ColourEntryDialog(Color.FromArgb(r.ColorArgb)))
                {
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;

                    Color c = dlg.Result;
                    r.ColorArgb = Color.FromArgb(255, c.R, c.G, c.B).ToArgb();
                }

                updating = true;
                ShowRule();
                updating = false;
                list.Invalidate();
                Edited?.Invoke("Change mask colour", false);
            };

            growSlider.Scroll += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.MaskGrow = growSlider.Value;
                growLabel.Text = "Grow affected area: " + fx.MaskGrow + " px";

                Edited?.Invoke("Change mask growth", true);
            };

            specksSlider.Scroll += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.MaskMinSpeck = specksSlider.Value;
                specksLabel.Text = SpeckText(fx.MaskMinSpeck);
                Edited?.Invoke("Change speck filter", true);
            };
        }

        public void SetPicking(bool on)
        {
            pickButton.Text = on ? "Cancel picking" : "Pick from video";
        }

        // null hides the panel
        public void Bind(EffectLayer layer)
        {
            updating = true;
            try
            {
                bool same = ReferenceEquals(fx, layer);
                int sel = same ? list.SelectedIndex : 0;
                fx = layer;

                Visible = layer != null;

                if (layer == null)
                {
                    list.Items.Clear();
                    return;
                }

                enableCheck.Checked = layer.UseColourMask;
                Reload(sel);
                ShowRule();
                ApplyVisibility();

                growSlider.Value = Math.Max(growSlider.Minimum, Math.Min(growSlider.Maximum, layer.MaskGrow));
                growLabel.Text = "Grow affected area: " + layer.MaskGrow + " px";
                specksSlider.Value = Math.Max(specksSlider.Minimum,
    Math.Min(specksSlider.Maximum, layer.MaskMinSpeck));
                specksLabel.Text = SpeckText(layer.MaskMinSpeck);
            }
            finally
            {
                updating = false;
            }
        }

        public void AddColour(Color c)
        {
            if (fx == null) return;

            fx.MaskRules.Add(new MaskRule
            {
                ColorArgb = Color.FromArgb(255, c.R, c.G, c.B).ToArgb(),
                Tolerance = 10,
                Exclude = false
            });
            fx.UseColourMask = true;      // adding a colour switches the mask on

            updating = true;
            enableCheck.Checked = true;
            Reload(fx.MaskRules.Count - 1);
            ShowRule();
            ApplyVisibility();
            updating = false;

            Edited?.Invoke("Add mask colour", false);
        }

        // ---------- helpers ----------

        private TrackBar MakeSlider(int min, int max)
        {
            return new TrackBar
            {
                AutoSize = false,
                Height = 30,
                TickStyle = TickStyle.None,
                Minimum = min,
                Maximum = max
            };
        }

        private void AddRow(Control c, bool stretch, List<Control> group)
        {
            c.Margin = new Padding(3);
            c.Anchor = stretch ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;

            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowCount = RowStyles.Count;
            Controls.Add(c, 0, RowCount - 1);

            if (group != null) group.Add(c);
        }

        private void Reload(int sel)
        {
            list.Items.Clear();
            foreach (MaskRule r in fx.MaskRules)
                list.Items.Add(r);

            if (list.Items.Count == 0) sel = -1;
            else if (sel < 0) sel = 0;
            else if (sel >= list.Items.Count) sel = list.Items.Count - 1;

            list.SelectedIndex = sel;
        }

        // Call with 'updating' already true
        private void ShowRule()
        {
            MaskRule r = Selected;
            if (r == null) return;

            Color c = Color.FromArgb(r.ColorArgb);
            selectedLabel.Text = "Selected colour: #" +
                c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            modeCombo.SelectedIndex = r.Exclude ? 1 : 0;
            toleranceSlider.Value = Math.Max(toleranceSlider.Minimum,
     Math.Min(toleranceSlider.Maximum, (int)Math.Round(r.Tolerance * 2)));
            toleranceLabel.Text = "Tolerance: " + r.Tolerance.ToString("0.0");
        }

        private void ApplyVisibility()
        {
            bool on = fx != null && fx.UseColourMask;
            bool hasRule = on && list.SelectedIndex >= 0;

            foreach (Control c in maskControls) c.Visible = on;
            foreach (Control c in ruleControls) c.Visible = hasRule;
            removeButton.Enabled = hasRule;
        }

        private void DrawRule(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;

            e.DrawBackground();
            var rule = (MaskRule)list.Items[e.Index];
            Color c = Color.FromArgb(rule.ColorArgb);

            using (var b = new SolidBrush(c))
                e.Graphics.FillRectangle(b, e.Bounds.X + 3, e.Bounds.Y + 3, 22, e.Bounds.Height - 6);
            e.Graphics.DrawRectangle(Pens.Gray, e.Bounds.X + 3, e.Bounds.Y + 3, 22, e.Bounds.Height - 7);

            string text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2") +
                          (rule.Exclude ? "   protect" : "   affect") +
                          "   \u00B1" + rule.Tolerance.ToString("0.#");

            using (var tb = new SolidBrush(e.ForeColor))
                e.Graphics.DrawString(text, e.Font, tb, e.Bounds.X + 32, e.Bounds.Y + 3);

            e.DrawFocusRectangle();
        }

        private static string SpeckText(int n)
        {
            return n == 0 ? "Ignore specks: off" : "Ignore specks smaller than: " + n + " px";
        }

    }
}