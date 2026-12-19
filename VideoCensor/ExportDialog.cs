using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoCensor
{
    public class ExportDialog : Form
    {
        private readonly ExportOptions options;
        private readonly long totalFrames;

        private ComboBox formatCombo, qualityCombo;
        private Label pathLabel, statusLabel, hintLabel;
        private ProgressBar bar;
        private Button startButton, cancelButton;
        private CancellationTokenSource cts;
        private bool running;

        public ExportDialog(string videoPath, List<Tracker> trackers, long totalFrames)
        {
            this.totalFrames = Math.Max(1, totalFrames);
            options = new ExportOptions { VideoPath = videoPath, Trackers = trackers };

            Text = "Export video";
            ClientSize = new Size(450, 295);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label { Text = "Format", AutoSize = true, Location = new Point(15, 15) });
            formatCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(15, 35),
                Width = 420
            };
            string sourceExt = System.IO.Path.GetExtension(videoPath).ToLowerInvariant();
            bool sourceIsGif = sourceExt == ".gif";

            var formats = new List<object>
{
    "MP4 (H.264, with audio)",
    "WebM (VP9, with audio)"
};
            if (sourceIsGif)
                formats.Add("GIF (animated, no audio, large files)");

            formatCombo.Items.AddRange(formats.ToArray());
            formatCombo.SelectedIndex = sourceIsGif ? 2 : sourceExt == ".webm" ? 1 : 0;
            Controls.Add(formatCombo);

            Controls.Add(new Label { Text = "Quality", AutoSize = true, Location = new Point(15, 70) });
            qualityCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(15, 90),
                Width = 420
            };
            qualityCombo.Items.AddRange(new object[]
            {
                "High (large file)",
                "Medium (recommended)",
                "Small (lower quality)"
            });
            qualityCombo.SelectedIndex = 1;
            Controls.Add(qualityCombo);

            hintLabel = new Label
            {
                ForeColor = SystemColors.GrayText,
                Location = new Point(15, 118),
                Size = new Size(420, 34)
            };
            Controls.Add(hintLabel);

            pathLabel = new Label
            {
                AutoEllipsis = true,
                Location = new Point(15, 158),
                Size = new Size(420, 36)
            };
            Controls.Add(pathLabel);

            bar = new ProgressBar
            {
                Location = new Point(15, 203),
                Size = new Size(420, 22),
                Maximum = (int)Math.Min(int.MaxValue, this.totalFrames),
                Visible = false
            };
            Controls.Add(bar);

            statusLabel = new Label
            {
                AutoEllipsis = true,
                Location = new Point(15, 231),
                Size = new Size(420, 20)
            };
            Controls.Add(statusLabel);

            startButton = new Button { Text = "Start", Location = new Point(265, 257), Size = new Size(80, 28) };
            cancelButton = new Button { Text = "Cancel", Location = new Point(355, 257), Size = new Size(80, 28) };
            Controls.Add(startButton);
            Controls.Add(cancelButton);

            formatCombo.SelectedIndexChanged += (s, e) => RefreshText();
            startButton.Click += (s, e) => StartExport();
            cancelButton.Click += (s, e) =>
            {
                if (running) { cts.Cancel(); statusLabel.Text = "Cancelling..."; }
                else Close();
            };

            FormClosing += (s, e) =>
            {
                if (running)
                {
                    e.Cancel = true;
                    cts.Cancel();
                    statusLabel.Text = "Cancelling...";
                }
            };

            RefreshText();
        }

        private ExportFormat SelectedFormat { get { return (ExportFormat)formatCombo.SelectedIndex; } }

        private void RefreshText()
        {
            pathLabel.Text = "Output: " + VideoExporter.NextExportPath(options.VideoPath, SelectedFormat);

            hintLabel.Text = SelectedFormat == ExportFormat.Gif
                ? "GIF quality: High = original size, up to 50 fps. Medium = up to 640 px wide, 25 fps. Small = up to 480 px wide, 15 fps."
                : "Quality sets the compression. Higher quality gives a larger file.";
        }

        private async void StartExport()
        {
            string ffmpeg = VideoExporter.FindFfmpeg();

            if (ffmpeg == null)
            {
                MessageBox.Show(
                    "ffmpeg.exe was not found.\n\nPlace ffmpeg.exe in the same folder as " +
                    "VideoCensor.exe (or add it to your PATH) and try again.",
                    "Export");
                return;
            }

            options.Format = SelectedFormat;
            options.OutputPath = VideoExporter.NextExportPath(options.VideoPath, options.Format);
            options.Quality = (ExportQuality)qualityCombo.SelectedIndex;
            pathLabel.Text = "Output: " + options.OutputPath;

            running = true;
            formatCombo.Enabled = false;
            qualityCombo.Enabled = false;
            startButton.Enabled = false;
            bar.Visible = true;
            bar.Value = 0;
            statusLabel.Text = "Exporting...";

            cts = new CancellationTokenSource();

            var progress = new Progress<long>(n =>
            {
                if (IsDisposed) return;
                bar.Value = (int)Math.Min(bar.Maximum, n);
                statusLabel.Text = "Frame " + n + " of about " + totalFrames;
            });

            ExportResult result;
            try
            {
                result = await Task.Run(() =>
                    VideoExporter.Run(options, ffmpeg, cts.Token, progress));
            }
            catch (Exception ex)
            {
                result = new ExportResult { Message = ex.Message };
            }

            running = false;
            cts.Dispose();

            if (result.Success)
            {
                DialogResult open = MessageBox.Show(
                    "Export complete:\n" + options.OutputPath + "\n\nShow it in its folder?",
                    "Export", MessageBoxButtons.YesNo, MessageBoxIcon.Information);

                if (open == DialogResult.Yes)
                    Process.Start("explorer.exe", "/select,\"" + options.OutputPath + "\"");

                DialogResult = DialogResult.OK;
                Close();
            }
            else if (result.Cancelled)
            {
                Close();
            }
            else
            {
                MessageBox.Show("Export failed:\n" + result.Message, "Export",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);

                formatCombo.Enabled = true;
                qualityCombo.Enabled = true;
                startButton.Enabled = true;
                bar.Visible = false;
                statusLabel.Text = "";
                RefreshText();
            }
        }
    }
}