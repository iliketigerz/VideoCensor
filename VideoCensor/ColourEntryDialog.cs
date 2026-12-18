using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace VideoCensor
{
    public class ColourEntryDialog : Form
    {
        private readonly TextBox hexBox;
        private readonly NumericUpDown rBox, gBox, bBox;
        private readonly Panel swatch;
        private bool syncing;
        private Color current;

        public Color Result { get { return current; } }

        public ColourEntryDialog(Color initial)
        {
            Text = "Add colour";
            ClientSize = new Size(310, 200);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label { Text = "Hex", AutoSize = true, Location = new Point(15, 18) });
            hexBox = new TextBox { Location = new Point(65, 15), Width = 90 };
            Controls.Add(hexBox);

            rBox = AddChannel("R", 52);
            gBox = AddChannel("G", 82);
            bBox = AddChannel("B", 112);

            swatch = new Panel
            {
                Location = new Point(180, 15),
                Size = new Size(115, 60),
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(swatch);

            var palette = new Button
            {
                Text = "Palette...",
                Location = new Point(180, 85),
                Size = new Size(115, 26)
            };
            palette.Click += (s, e) =>
            {
                using (var dlg = new ColorDialog { Color = current, FullOpen = true })
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        SetColour(dlg.Color);
            };
            Controls.Add(palette);

            var ok = new Button { Text = "OK", Location = new Point(125, 160), Size = new Size(80, 28) };
            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(215, 160),
                Size = new Size(80, 28)
            };
            Controls.Add(ok);
            Controls.Add(cancel);
            CancelButton = cancel;
            AcceptButton = ok;

            ok.Click += (s, e) =>
            {
                if (TryParseHex(hexBox.Text, out _))
                    DialogResult = DialogResult.OK;
                else
                    MessageBox.Show("Enter a hex colour such as #FF8800.", "Add colour");
            };

            hexBox.TextChanged += (s, e) =>
            {
                if (syncing) return;

                if (TryParseHex(hexBox.Text, out Color c))
                {
                    hexBox.BackColor = SystemColors.Window;
                    SetColour(c, false);
                }
                else
                    hexBox.BackColor = Color.MistyRose;
            };

            EventHandler fromNumbers = (s, e) =>
            {
                if (syncing) return;
                SetColour(Color.FromArgb(255, (int)rBox.Value, (int)gBox.Value, (int)bBox.Value));
            };
            rBox.ValueChanged += fromNumbers;
            gBox.ValueChanged += fromNumbers;
            bBox.ValueChanged += fromNumbers;

            SetColour(Color.FromArgb(255, initial.R, initial.G, initial.B));
        }

        private NumericUpDown AddChannel(string name, int y)
        {
            Controls.Add(new Label { Text = name, AutoSize = true, Location = new Point(15, y + 3) });
            var box = new NumericUpDown { Location = new Point(65, y), Width = 60, Minimum = 0, Maximum = 255 };
            Controls.Add(box);
            return box;
        }

        // updateHex=false while the user is still typing in the hex box
        private void SetColour(Color c, bool updateHex = true)
        {
            syncing = true;

            current = c;
            rBox.Value = c.R;
            gBox.Value = c.G;
            bBox.Value = c.B;
            if (updateHex)
                hexBox.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            swatch.BackColor = c;

            syncing = false;
        }

        private static bool TryParseHex(string text, out Color c)
        {
            c = Color.Empty;
            string s = (text ?? "").Trim().TrimStart('#');

            if (s.Length == 3)
                s = string.Concat(s.Select(ch => new string(ch, 2)));

            if (s.Length != 6 ||
                !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
                return false;

            c = Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
            return true;
        }
    }
}