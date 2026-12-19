using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VideoCensor
{
    public class ColourTrackingDialog : Form
    {
        private readonly ColourTrackingSettings work;
        private readonly Bitmap frame;
        private bool updating;

        private readonly ComboBox modeCombo, ruleModeCombo;
        private readonly Label descriptionLabel, toleranceLabel, blobLabel;
        private readonly PictureBox picture;
        private readonly ListBox list;
        private readonly Button removeButton;
        private readonly TrackBar toleranceSlider, blobSlider;

        private readonly OpenCvSharp.Mat source;
        private readonly CheckBox showMatch;
        private Bitmap overlay;

        private readonly CheckBox fitCheck;

        // The edited copy. Only meaningful when the dialog returned OK.
        public ColourTrackingSettings Result { get { return work; } }

        private MaskRule Selected { get { return list.SelectedItem as MaskRule; } }

        public ColourTrackingDialog(ColourTrackingSettings current, Bitmap currentFrame,
     string trackerName, OpenCvSharp.Mat sourceFrame)
        {
            work = current.Clone();
            frame = currentFrame;
            source = sourceFrame;

            Text = "Colour tracking - " + trackerName;
            ClientSize = new Size(520, 744);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label { Text = "Method", AutoSize = true, Location = new Point(12, 14) });

            modeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(90, 10),
                Width = 418
            };
            modeCombo.Items.AddRange(new object[]
            {
                "Off - ordinary tracking",
                "Follow colour - only look at the object's colour",
                "Colour blob - follow the centre of the colour"
            });
            Controls.Add(modeCombo);

            descriptionLabel = new Label
            {
                Location = new Point(12, 42),
                Size = new Size(496, 50),
                ForeColor = SystemColors.GrayText
            };
            Controls.Add(descriptionLabel);

            Controls.Add(new Label
            {
                Text = "Left-click the picture to add a colour to follow. Right-click to add a colour to ignore (background).",
                Location = new Point(12, 96),
                Size = new Size(496, 32)
            });

            picture = new PictureBox
            {
                Location = new Point(12, 130),
                Size = new Size(496, 230),
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Cross,
                BackColor = Color.Black,
                Image = frame
            };
            Controls.Add(picture);

            list = new ListBox
            {
                Location = new Point(12, 368),
                Size = new Size(496, 100),
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 22,
                IntegralHeight = false
            };
            Controls.Add(list);

            var addButton = new Button
            {
                Text = "Add colour...",
                Location = new Point(12, 474),
                Size = new Size(110, 26)
            };
            removeButton = new Button
            {
                Text = "Remove",
                Location = new Point(130, 474),
                Size = new Size(80, 26),
                Enabled = false
            };
            Controls.Add(addButton);
            Controls.Add(removeButton);

            showMatch = new CheckBox
            {
                Text = "Show what matches (bright = matches)",
                AutoSize = true,
                Location = new Point(230, 478)
            };
            Controls.Add(showMatch);
            showMatch.CheckedChanged += (s, e) => RefreshPreview();
            FormClosed += (s, e) =>
            {
                picture.Image = null;
                if (overlay != null) overlay.Dispose();
            };

            Controls.Add(new Label
            {
                Text = "This colour is",
                AutoSize = true,
                Location = new Point(12, 512)
            });
            ruleModeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(100, 508),
                Width = 408,
                Enabled = false
            };
            ruleModeCombo.Items.AddRange(new object[]
                { "Followed (the object)", "Ignored (the background)" });
            ruleModeCombo.SelectedIndex = 0;
            Controls.Add(ruleModeCombo);

            toleranceLabel = new Label
            {
                Location = new Point(12, 544),
                Size = new Size(496, 18)
            };
            toleranceSlider = new TrackBar
            {
                AutoSize = false,
                Location = new Point(8, 562),
                Size = new Size(504, 30),
                TickStyle = TickStyle.None,
                Minimum = 1,
                Maximum = 80,
                Enabled = false
            };
            Controls.Add(toleranceLabel);
            Controls.Add(toleranceSlider);

            blobLabel = new Label
            {
                Location = new Point(12, 604),
                Size = new Size(496, 18)
            };
            blobSlider = new TrackBar
            {
                AutoSize = false,
                Location = new Point(8, 622),
                Size = new Size(504, 30),
                TickStyle = TickStyle.None,
                Minimum = 5,
                Maximum = 90
            };
            Controls.Add(blobLabel);
            Controls.Add(blobSlider);

            fitCheck = new CheckBox
            {
                Text = "Resize the box to fit the coloured area (keeps the margin you drew around it)",
                AutoSize = false,
                Location = new Point(12, 660),
                Size = new Size(496, 36)
            };
            fitCheck.CheckedChanged += (s, e) =>
            {
                if (!updating) work.FitToColour = fitCheck.Checked;
            };
            Controls.Add(fitCheck);

            var ok = new Button { Text = "OK", Location = new Point(340, 704), Size = new Size(80, 28) };
            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(430, 704),
                Size = new Size(80, 28)
            };
            Controls.Add(ok);
            Controls.Add(cancel);
            CancelButton = cancel;

            // ---- wiring ----
            list.DrawItem += DrawRule;

            list.SelectedIndexChanged += (s, e) => ShowRule();

            modeCombo.SelectedIndexChanged += (s, e) =>
            {
                if (updating) return;
                work.Mode = (ColourTrackMode)modeCombo.SelectedIndex;
                RefreshMode();
            };

            picture.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;

                Color? c = SampleAt(e.Location);
                if (c.HasValue)
                    AddRule(c.Value, e.Button == MouseButtons.Right);
            };

            addButton.Click += (s, e) =>
            {
                using (var dlg = new ColourEntryDialog(Color.White))
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        AddRule(dlg.Result, false);
            };

            removeButton.Click += (s, e) =>
            {
                int i = list.SelectedIndex;
                if (i < 0) return;

                work.Rules.RemoveAt(i);
                Reload(Math.Min(i, work.Rules.Count - 1));
            };

            ruleModeCombo.SelectedIndexChanged += (s, e) =>
            {
                MaskRule r = Selected;
                if (updating || r == null) return;
                r.Exclude = ruleModeCombo.SelectedIndex == 1;
                list.Invalidate();
                RefreshPreview();
            };

            toleranceSlider.Scroll += (s, e) =>
            {
                MaskRule r = Selected;
                if (updating || r == null) return;
                r.Tolerance = toleranceSlider.Value / 2.0;
                toleranceLabel.Text = "Tolerance: " + r.Tolerance.ToString("0.0");
                list.Invalidate();
                RefreshPreview();
            };

            blobSlider.Scroll += (s, e) =>
            {
                if (updating) return;
                work.MinBlobPercent = blobSlider.Value;
                blobLabel.Text = BlobText();
            };

            ok.Click += (s, e) =>
            {
                if (work.Mode != ColourTrackMode.Off && work.Rules.Count == 0)
                {
                    MessageBox.Show("Add at least one colour, or set the method to Off.",
                        "Colour tracking");
                    return;
                }

                if (work.Mode == ColourTrackMode.ColourBlob &&
                    !work.Rules.Exists(r => !r.Exclude))
                {
                    MessageBox.Show("Colour blob needs at least one colour to follow.",
                        "Colour tracking");
                    return;
                }

                DialogResult = DialogResult.OK;
            };

            updating = true;
            modeCombo.SelectedIndex = (int)work.Mode;
            blobSlider.Value = Math.Max(blobSlider.Minimum,
                Math.Min(blobSlider.Maximum, work.MinBlobPercent));
            fitCheck.Checked = work.FitToColour;
            updating = false;

            Reload(0);
            RefreshMode();
        }

        private void RefreshPreview()
        {
            Bitmap old = overlay;
            overlay = null;

            if (showMatch.Checked && source != null && work.Rules.Count > 0)
            {
                var helper = new EffectLayer
                {
                    Type = EffectType.GaussianBlur,
                    UseColourMask = true,
                    MaskRules = new List<MaskRule>(work.Rules)
                };

                using (OpenCvSharp.Mat mask = EffectRenderer.BuildColourMask(source, helper))
                using (var dim = new OpenCvSharp.Mat())
                {
                    source.ConvertTo(dim, source.Type(), 0.25, 0);
                    source.CopyTo(dim, mask);
                    overlay = MatToBitmap(dim);
                }
            }

            picture.Image = overlay ?? frame;
            if (old != null) old.Dispose();
        }

        private static Bitmap MatToBitmap(OpenCvSharp.Mat m)
        {
            int w = m.Width, h = m.Height;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);

            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[w * 3];
                long step = m.Step();

                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(IntPtr.Add(m.Data, (int)(y * step)), row, 0, row.Length);
                    Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), row.Length);
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }

            return bmp;
        }

        private void RefreshMode()
        {
            switch (work.Mode)
            {
                case ColourTrackMode.FollowColour:
                    descriptionLabel.Text =
                        "Optical flow only looks at pixels matching the followed colours, and ignores the " +
                        "ignored ones. Good for an object moving across a busy or moving background.";
                    break;
                case ColourTrackMode.ColourBlob:
                    descriptionLabel.Text =
                        "Follows the centre of the area that matches the followed colours. Best for a plain, " +
                        "solid-coloured object. Position only: rotation and size changes are not followed.";
                    break;
                default:
                    descriptionLabel.Text = "Normal tracking. The colours below are not used.";
                    break;
            }

            blobSlider.Enabled = work.Mode == ColourTrackMode.ColourBlob;
            blobLabel.Text = BlobText();
            fitCheck.Enabled = work.Mode != ColourTrackMode.Off;
        }

        private string BlobText()
        {
            return "Lost when the colour area shrinks below " + work.MinBlobPercent +
                   "% of its starting size (blob method)";
        }

        private void Reload(int sel)
        {
            list.Items.Clear();
            foreach (MaskRule r in work.Rules)
                list.Items.Add(r);

            if (list.Items.Count > 0)
                list.SelectedIndex = Math.Max(0, Math.Min(sel, list.Items.Count - 1));

            ShowRule();
            RefreshPreview();
        }

        private void ShowRule()
        {
            MaskRule r = Selected;
            bool has = r != null;

            updating = true;
            ruleModeCombo.Enabled = toleranceSlider.Enabled = removeButton.Enabled = has;

            if (has)
            {
                ruleModeCombo.SelectedIndex = r.Exclude ? 1 : 0;
                toleranceSlider.Value = Math.Max(toleranceSlider.Minimum,
                    Math.Min(toleranceSlider.Maximum, (int)Math.Round(r.Tolerance * 2)));
                toleranceLabel.Text = "Tolerance: " + r.Tolerance.ToString("0.0");
            }
            else
            {
                toleranceLabel.Text = "Tolerance";
            }
            updating = false;
        }

        private void AddRule(Color c, bool ignore)
        {
            work.Rules.Add(new MaskRule
            {
                ColorArgb = Color.FromArgb(255, c.R, c.G, c.B).ToArgb(),
                Tolerance = 10,
                Exclude = ignore
            });

            Reload(work.Rules.Count - 1);
        }

        // Average of a 3x3 patch under the mouse, from the original (effect-free) frame
        private Color? SampleAt(Point location)
        {
            if (frame == null) return null;

            float scale = Math.Min(
                (float)picture.ClientSize.Width / frame.Width,
                (float)picture.ClientSize.Height / frame.Height);
            float w = frame.Width * scale, h = frame.Height * scale;
            float ox = (picture.ClientSize.Width - w) / 2f;
            float oy = (picture.ClientSize.Height - h) / 2f;

            int x = (int)((location.X - ox) / scale);
            int y = (int)((location.Y - oy) / scale);

            if (x < 0 || y < 0 || x >= frame.Width || y >= frame.Height)
                return null;

            int r = 0, g = 0, b = 0, n = 0;

            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int px = x + dx, py = y + dy;
                    if (px < 0 || py < 0 || px >= frame.Width || py >= frame.Height) continue;

                    Color c = frame.GetPixel(px, py);
                    r += c.R; g += c.G; b += c.B; n++;
                }

            return Color.FromArgb(r / n, g / n, b / n);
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
                          (rule.Exclude ? "   ignore" : "   follow") +
                          "   \u00B1" + rule.Tolerance.ToString("0.#");

            using (var tb = new SolidBrush(e.ForeColor))
                e.Graphics.DrawString(text, e.Font, tb, e.Bounds.X + 32, e.Bounds.Y + 3);

            e.DrawFocusRectangle();
        }
    }
}