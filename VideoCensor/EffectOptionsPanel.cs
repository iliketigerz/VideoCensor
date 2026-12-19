using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using static VideoCensor.EffectLayer;

namespace VideoCensor
{
    public class EffectOptionsPanel : TableLayoutPanel
    {
        private EffectLayer fx;
        private bool updating;

        private readonly List<Control> textControls = new List<Control>();
        private readonly List<Control> hsvControls = new List<Control>();
        private readonly List<Control> glitchControls = new List<Control>();
        private readonly List<Control> noiseControls = new List<Control>();

        private readonly TextBox textBox;
        private readonly ComboBox fontCombo, glitchCombo;
        private readonly CheckBox boldCheck, fitCheck, fillCheck, noiseColourCheck;
        private readonly Label sizeLabel, hueLabel, satLabel, briLabel;
        private readonly TrackBar sizeSlider, hueSlider, satSlider, briSlider;
        private readonly Button textColourButton, fillColourButton;

        // (undo label, continuous). Continuous edits are grouped into one undo step.
        public event Action<string, bool> Edited;

        public EffectOptionsPanel()
        {
            ColumnCount = 1;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(0);
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Color dark = Color.FromArgb(30, 30, 30);

            // ---- text ----
            AddRow(Caption("Text"), false, textControls);

            textBox = new TextBox
            {
                Multiline = true,
                AcceptsReturn = true,
                ScrollBars = ScrollBars.Vertical,
                Height = 54,
                BackColor = dark,
                ForeColor = Color.White
            };
            AddRow(textBox, true, textControls);

            AddRow(Caption("Font"), false, textControls);
            fontCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = dark,
                ForeColor = Color.White
            };
            foreach (FontFamily f in FontFamily.Families)
                fontCombo.Items.Add(f.Name);
            AddRow(fontCombo, true, textControls);

            boldCheck = new CheckBox { Text = "Bold", AutoSize = true, ForeColor = Color.White };
            fitCheck = new CheckBox
            {
                Text = "Fit the text to the area",
                AutoSize = true,
                ForeColor = Color.White
            };
            AddRow(boldCheck, false, textControls);
            AddRow(fitCheck, false, textControls);

            sizeLabel = new Label { AutoSize = true, ForeColor = Color.White };
            sizeSlider = MakeSlider(5, 100);
            AddRow(sizeLabel, false, textControls);
            AddRow(sizeSlider, true, textControls);

            textColourButton = new Button { Text = "Text colour...", Size = new Size(120, 28) };
            AddRow(textColourButton, false, textControls);

            fillCheck = new CheckBox
            {
                Text = "Fill behind the text",
                AutoSize = true,
                ForeColor = Color.White
            };
            fillColourButton = new Button { Text = "Fill colour...", Size = new Size(120, 28) };
            AddRow(fillCheck, false, textControls);
            AddRow(fillColourButton, false, textControls);

            // ---- colour shift ----
            hueLabel = new Label { AutoSize = true, ForeColor = Color.White };
            hueSlider = MakeSlider(-180, 180);
            satLabel = new Label { AutoSize = true, ForeColor = Color.White };
            satSlider = MakeSlider(-100, 100);
            briLabel = new Label { AutoSize = true, ForeColor = Color.White };
            briSlider = MakeSlider(-100, 100);

            AddRow(hueLabel, false, hsvControls);
            AddRow(hueSlider, true, hsvControls);
            AddRow(satLabel, false, hsvControls);
            AddRow(satSlider, true, hsvControls);
            AddRow(briLabel, false, hsvControls);
            AddRow(briSlider, true, hsvControls);

            // ---- glitch ----
            AddRow(Caption("Glitch style"), false, glitchControls);
            glitchCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = dark,
                ForeColor = Color.White
            };
            glitchCombo.Items.AddRange(new object[]
            {
                "Colour split (red and blue pushed apart)",
                "Shifted slices (bands slide sideways)",
                "Corrupted blocks (patches in the wrong place)"
            });
            AddRow(glitchCombo, true, glitchControls);

            // ---- noise ----
            noiseColourCheck = new CheckBox
            {
                Text = "Coloured noise",
                AutoSize = true,
                ForeColor = Color.White
            };
            AddRow(noiseColourCheck, false, noiseControls);

            // ---- wiring ----
            textBox.TextChanged += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.TextValue = textBox.Text;
                Edited?.Invoke("Change text", true);
            };

            fontCombo.SelectedIndexChanged += (s, e) =>
            {
                if (updating || fx == null || fontCombo.SelectedItem == null) return;
                fx.FontName = (string)fontCombo.SelectedItem;
                Edited?.Invoke("Change font", false);
            };

            boldCheck.CheckedChanged += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.TextBold = boldCheck.Checked;
                Edited?.Invoke("Change text style", false);
            };

            fitCheck.CheckedChanged += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.TextAutoFit = fitCheck.Checked;
                sizeSlider.Enabled = !fx.TextAutoFit;
                Edited?.Invoke("Change text fitting", false);
            };

            sizeSlider.Scroll += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.TextSizePercent = sizeSlider.Value;
                sizeLabel.Text = SizeText(fx.TextSizePercent);
                Edited?.Invoke("Change text size", true);
            };

            textColourButton.Click += (s, e) =>
            {
                if (fx == null) return;
                Color c = PickColour(Color.FromArgb(fx.TextColorArgb));
                if (c.IsEmpty) return;

                fx.TextColorArgb = c.ToArgb();
                Paint(textColourButton, c);
                Edited?.Invoke("Change text colour", false);
            };

            fillCheck.CheckedChanged += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.TextBackground = fillCheck.Checked;
                fillColourButton.Enabled = fx.TextBackground;
                Edited?.Invoke("Change text fill", false);
            };

            fillColourButton.Click += (s, e) =>
            {
                if (fx == null) return;
                Color c = PickColour(Color.FromArgb(fx.TextBackColorArgb));
                if (c.IsEmpty) return;

                fx.TextBackColorArgb = c.ToArgb();
                Paint(fillColourButton, c);
                Edited?.Invoke("Change text fill colour", false);
            };

            hueSlider.Scroll += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.HueShift = hueSlider.Value;
                hueLabel.Text = "Hue shift: " + fx.HueShift + "\u00B0";
                Edited?.Invoke("Change hue", true);
            };

            satSlider.Scroll += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.Saturation = satSlider.Value;
                satLabel.Text = "Saturation: " + fx.Saturation + "%";
                Edited?.Invoke("Change saturation", true);
            };

            briSlider.Scroll += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.Brightness = briSlider.Value;
                briLabel.Text = "Brightness: " + fx.Brightness + "%";
                Edited?.Invoke("Change brightness", true);
            };

            glitchCombo.SelectedIndexChanged += (s, e) =>
            {
                if (updating || fx == null || glitchCombo.SelectedIndex < 0) return;
                fx.GlitchStyle = (GlitchMode)glitchCombo.SelectedIndex;
                Edited?.Invoke("Change glitch style", false);
            };

            noiseColourCheck.CheckedChanged += (s, e) =>
            {
                if (updating || fx == null) return;
                fx.NoiseColoured = noiseColourCheck.Checked;
                Edited?.Invoke("Change noise colour", false);
            };

            SetGroup(textControls, false);
            SetGroup(hsvControls, false);
            SetGroup(glitchControls, false);
            SetGroup(noiseControls, false);
        }

        // null hides the panel
        public void Bind(EffectLayer layer)
        {
            updating = true;
            try
            {
                fx = layer;
                Visible = layer != null;
                if (layer == null) return;

                SetGroup(textControls, layer.Type == EffectType.Text);
                SetGroup(hsvControls, layer.Type == EffectType.ColourShift);
                SetGroup(glitchControls, layer.Type == EffectType.Glitch);
                SetGroup(noiseControls, layer.Type == EffectType.Noise);

                if (textBox.Text != (layer.TextValue ?? ""))
                    textBox.Text = layer.TextValue ?? "";
                fontCombo.SelectedIndex = fontCombo.Items.IndexOf(layer.FontName);
                boldCheck.Checked = layer.TextBold;
                fitCheck.Checked = layer.TextAutoFit;
                sizeSlider.Enabled = !layer.TextAutoFit;
                sizeSlider.Value = Math.Max(sizeSlider.Minimum,
                    Math.Min(sizeSlider.Maximum, layer.TextSizePercent));
                sizeLabel.Text = SizeText(layer.TextSizePercent);
                fillCheck.Checked = layer.TextBackground;
                fillColourButton.Enabled = layer.TextBackground;
                Paint(textColourButton, Color.FromArgb(layer.TextColorArgb));
                Paint(fillColourButton, Color.FromArgb(layer.TextBackColorArgb));

                hueSlider.Value = Math.Max(hueSlider.Minimum, Math.Min(hueSlider.Maximum, layer.HueShift));
                satSlider.Value = Math.Max(satSlider.Minimum, Math.Min(satSlider.Maximum, layer.Saturation));
                briSlider.Value = Math.Max(briSlider.Minimum, Math.Min(briSlider.Maximum, layer.Brightness));
                hueLabel.Text = "Hue shift: " + layer.HueShift + "\u00B0";
                satLabel.Text = "Saturation: " + layer.Saturation + "%";
                briLabel.Text = "Brightness: " + layer.Brightness + "%";

                glitchCombo.SelectedIndex = (int)layer.GlitchStyle;
                noiseColourCheck.Checked = layer.NoiseColoured;
            }
            finally
            {
                updating = false;
            }
        }

        // ---------- helpers ----------

        private static string SizeText(int percent)
        {
            return "Text size: " + percent + "% of the area's height";
        }

        private Label Caption(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = Color.FromArgb(170, 170, 170)
            };
        }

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

            group.Add(c);
        }

        private static void SetGroup(List<Control> group, bool visible)
        {
            foreach (Control c in group) c.Visible = visible;
        }

        private static void Paint(Button b, Color c)
        {
            b.BackColor = Color.FromArgb(255, c);
            b.ForeColor = c.GetBrightness() > 0.55f ? Color.Black : Color.White;
        }

        // Color.Empty if cancelled
        private Color PickColour(Color start)
        {
            using (var dlg = new ColorDialog { Color = start, FullOpen = true })
                return dlg.ShowDialog(FindForm()) == DialogResult.OK ? dlg.Color : Color.Empty;
        }
    }
}