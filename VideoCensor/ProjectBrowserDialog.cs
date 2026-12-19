using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VideoCensor
{
    public class ProjectBrowserDialog : Form
    {
        private const int ThumbW = 224, ThumbH = 126;

        private readonly ListView list;
        private readonly ImageList images;
        private readonly TextBox folderBox;
        private readonly Button openButton;

        public string SelectedPath { get; private set; }

        public ProjectBrowserDialog(string startFolder)
        {
            Text = "Open project";
            ClientSize = new Size(780, 540);
            MinimumSize = new Size(560, 380);
            StartPosition = FormStartPosition.CenterParent;

            images = new ImageList
            {
                ImageSize = new Size(ThumbW, ThumbH),
                ColorDepth = ColorDepth.Depth24Bit
            };

            list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.LargeIcon,
                LargeImageList = images,
                MultiSelect = false,
                ShowItemToolTips = true
            };

            var top = new Panel { Dock = DockStyle.Top, Height = 40 };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46 };

            Controls.Add(list);        // fill first, docked panels after
            Controls.Add(top);
            Controls.Add(bottom);

            top.Controls.Add(new Label { Text = "Folder", AutoSize = true, Location = new Point(10, 13) });

            folderBox = new TextBox
            {
                Location = new Point(60, 10),
                Width = 540,
                ReadOnly = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            top.Controls.Add(folderBox);

            var changeFolder = new Button
            {
                Text = "Change folder...",
                Location = new Point(610, 8),
                Size = new Size(160, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            top.Controls.Add(changeFolder);

            var otherFile = new Button
            {
                Text = "Browse for a file...",
                Location = new Point(10, 9),
                Size = new Size(150, 28)
            };
            openButton = new Button
            {
                Text = "Open",
                Location = new Point(590, 9),
                Size = new Size(85, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Enabled = false
            };
            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(685, 9),
                Size = new Size(85, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            bottom.Controls.Add(otherFile);
            bottom.Controls.Add(openButton);
            bottom.Controls.Add(cancel);
            CancelButton = cancel;

            list.SelectedIndexChanged += (s, e) =>
                openButton.Enabled = list.SelectedItems.Count > 0;
            list.ItemActivate += (s, e) => Accept();
            openButton.Click += (s, e) => Accept();

            changeFolder.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { SelectedPath = folderBox.Text })
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        LoadFolder(dlg.SelectedPath);
            };

            otherFile.Click += (s, e) =>
            {
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Filter = "VideoCensor project|*" + ProjectFile.Extension + "|All Files|*.*";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;

                    SelectedPath = dlg.FileName;
                    DialogResult = DialogResult.OK;
                }
            };

            FormClosed += (s, e) => images.Dispose();

            Shown += (s, e) => LoadFolder(startFolder);
        }

        private void Accept()
        {
            if (list.SelectedItems.Count == 0) return;

            SelectedPath = (string)list.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
        }

        private void LoadFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            folderBox.Text = folder;
            Cursor = Cursors.WaitCursor;
            list.BeginUpdate();

            try
            {
                list.Items.Clear();
                images.Images.Clear();

                var files = Directory.GetFiles(folder, "*" + ProjectFile.Extension)
                    .OrderByDescending(f => File.GetLastWriteTime(f))
                    .ToList();

                foreach (string file in files)
                {
                    using (Bitmap thumb = ProjectThumbs.Load(file, true))
                        images.Images.Add(Fit(thumb));

                    list.Items.Add(new ListViewItem(
                        Path.GetFileNameWithoutExtension(file), images.Images.Count - 1)
                    {
                        Tag = file,
                        ToolTipText = file + "\nModified " + File.GetLastWriteTime(file)
                    });
                }

                if (files.Count == 0)
                    Text = "Open project - no projects in this folder";
                else
                    Text = "Open project";
            }
            finally
            {
                list.EndUpdate();
                Cursor = Cursors.Default;
            }
        }

        private Bitmap Fit(Bitmap src)
        {
            var result = new Bitmap(ThumbW, ThumbH);

            using (Graphics g = Graphics.FromImage(result))
            {
                g.Clear(Color.FromArgb(30, 30, 30));

                if (src != null)
                {
                    float scale = Math.Min((float)ThumbW / src.Width, (float)ThumbH / src.Height);
                    float w = src.Width * scale, h = src.Height * scale;

                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, (ThumbW - w) / 2f, (ThumbH - h) / 2f, w, h);
                }
                else
                {
                    g.DrawString("No preview", Font, Brushes.Gray, 70, 54);
                }
            }

            return result;
        }
    }
}