using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoCensor
{
    public class ExportDialog : Form
    {
        private readonly ExportOptions options;
        private readonly long totalFrames;

        private ComboBox qualityCombo;
        private Label pathLabel, statusLabel;
        private ProgressBar bar;
        private Button startButton, cancelButton;
        private CancellationTokenSource cts;
        private bool running;

        public ExportDialog(string videoPath, List<Tracker> trackers, long totalFrames)
        {
            this.totalFrames = Math.Max(1, totalFrames);
            options = new ExportOptions { VideoPath = videoPath, Trackers = trackers };

            Text = "Export video";
            ClientSize = new Size(450, 215);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label
            {
                Text = "Quality",
                AutoSize = true,
                Location = new Point(15, 15)
            });

            qualityCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(15, 35),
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

            pathLabel = new Label
            {
                Text = "Output: " + VideoExporter.NextExportPath(videoPath),
                AutoEllipsis = true,
                Location = new Point(15, 70),
                Size = new Size(420, 36)
            };
            Controls.Add(pathLabel);

            bar = new ProgressBar
            {
                Location = new Point(15, 115),
                Size = new Size(420, 22),
                Maximum = (int)Math.Min(int.MaxValue, this.totalFrames),
                Visible = false
            };
            Controls.Add(bar);

            statusLabel = new Label
            {
                Text = "",
                AutoEllipsis = true,
                Location = new Point(15, 143),
                Size = new Size(420, 20)
            };
            Controls.Add(statusLabel);

            startButton = new Button
            {
                Text = "Start",
                Location = new Point(265, 175),
                Size = new Size(80, 28)
            };
            cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(355, 175),
                Size = new Size(80, 28)
            };
            Controls.Add(startButton);
            Controls.Add(cancelButton);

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

            options.OutputPath = VideoExporter.NextExportPath(options.VideoPath);
            options.Quality = (ExportQuality)qualityCombo.SelectedIndex;
            pathLabel.Text = "Output: " + options.OutputPath;

            running = true;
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

                qualityCombo.Enabled = true;
                startButton.Enabled = true;
                bar.Visible = false;
                statusLabel.Text = "";
            }
        }
    }
}