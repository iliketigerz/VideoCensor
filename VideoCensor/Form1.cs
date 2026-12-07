
using OpenCvSharp;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.IO;
//using OpenCvSharp;

namespace VideoCensor
{
    public partial class Form1 : Form
    {
        private VideoFile currentVideo;
        private Label videoInfoLabel;

        private OpenCvSharp.VideoCapture videoCapture;
        private OpenCvSharp.Mat currentFrame;
        private PictureBox videoPreview;
        private System.Windows.Forms.Timer playbackTimer;
        private bool isPlaying;
        private double videoFps = 30;
        private long currentFrameIndex;

        private Label frameCounter;

        //private TrackBar timelineSlider;
        private Label timeLabel;
        //private bool isUpdatingTimeline;
        private long totalVideoFrames;
        private TimelineControl timeline;

        private List<Tracker> trackers = new List<Tracker>();
        private Tracker selectedTracker;

        private bool isDrawingTracker;
        private System.Drawing.Point drawStart;
        private Rectangle drawRectangle;

        private int nextTrackerId = 1;

        private bool isMovingTracker;
        private PointF moveStart;   // video-space coordinates
        private TrackerRegion originalRegion;

        private const int HandleSize = 10;
        private int activeResizeHandle = -1;

        private OpenCvSharp.Rect resizedRegion;

        private CancellationTokenSource trackingCts;
        private bool isTracking;
        private long? trackStopFrame;
        private Button trackBackButton, trackForwardButton, stopTrackButton, markStopButton;
        private Label trackStatusLabel;

        private ListBox trackerList;
        private TextBox nameBox;
        private CheckBox enabledCheck, rotateCheck, scaleCheck;
        private Button deleteTrackerButton;
        private bool isUpdatingUi;
        private bool redefiningSelected;

        private Button playButton;
        private Bitmap frameBitmap;
        private byte[] rowBuffer;
        private long decoderNext;                 // frame the decoder will return next
        private FrameCache frameCache = new FrameCache(300L * 1024 * 1024);
        private readonly Stopwatch playClock = new Stopwatch();
        private long playStartFrame;
        private Bitmap trackPreviewBitmap;
        private long trackPreviewFrame;

        private ComboBox effectCombo, showEffectsCombo;
        private TrackBar amountSlider, opacitySlider;
        private Label amountLabel, opacityLabel;
        private Button colourButton;
        private bool lastRenderHadEffects;

        private string projectPath;
        private string lastSavedSnapshot = "";


        public Form1()
        {
            InitializeComponent();
            InitialiseInterface();
        }

        private void InitialiseInterface()
        {
            Text = "VideoCensor";
            Size = new System.Drawing.Size(1280, 800);
            MinimumSize = new System.Drawing.Size(1000, 700);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(35, 35, 35);
            ForeColor = Color.White;

            var mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = BackColor
            };

            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 230));

            Controls.Add(mainLayout);

            var menu = new MenuStrip
            {
                BackColor = SystemColors.Control,
                ForeColor = SystemColors.ControlText
            };

            var fileMenu = new ToolStripMenuItem("File");
            fileMenu.DropDownItems.Add(MakeMenuItem("Open video...", Keys.Control | Keys.O, OpenVideo));
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add(MakeMenuItem("Open project...", Keys.Control | Keys.Shift | Keys.O,
                (s, e) => OpenProject()));
            fileMenu.DropDownItems.Add(MakeMenuItem("Save project", Keys.Control | Keys.S,
                (s, e) => SaveProject(false)));
            fileMenu.DropDownItems.Add(MakeMenuItem("Save project as...", Keys.Control | Keys.Shift | Keys.S,
                (s, e) => SaveProject(true)));
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add(MakeMenuItem("Exit", Keys.None, (s, e) => Close()));

            menu.Items.Add(fileMenu);
            Controls.Add(menu);
            MainMenuStrip = menu;

            // Video preview
            var previewPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Black,
                Margin = new Padding(5)
            };

            videoPreview = new BufferedPictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Black,
                SizeMode = PictureBoxSizeMode.Zoom,
                Visible = false
            };

            previewPanel.Controls.Add(videoPreview);

            videoPreview.MouseDown += VideoPreview_MouseDown;
            videoPreview.MouseMove += VideoPreview_MouseMove;
            videoPreview.MouseUp += VideoPreview_MouseUp;
            videoPreview.Paint += VideoPreview_Paint;
            videoPreview.Resize += (s, e) => videoPreview.Invalidate();

            videoInfoLabel = new Label
            {
                Text = "No video loaded",
                ForeColor = Color.Gray,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter
            };

            var openButton = new Button
            {
                Text = "Open Video",
                Size = new System.Drawing.Size(110, 32),
                Location = new System.Drawing.Point(10, 10),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };

            openButton.Click += OpenVideo;

            previewPanel.Controls.Add(videoInfoLabel);
            previewPanel.Controls.Add(openButton);
            openButton.BringToFront();

            mainLayout.Controls.Add(previewPanel, 0, 0);

            // Properties panel
            var propertiesPanel = new Panel
            {
                AutoScroll = true,
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(45, 45, 45),
                Padding = new Padding(10)
            };

            var propertiesLabel = new Label
            {
                Text = "Trackers",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 8)
            };

            trackerList = new ListBox
            {
                Location = new System.Drawing.Point(10, 30),
                Size = new System.Drawing.Size(240, 150),
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 20,
            };

            nameBox = new TextBox
            {
                Location = new System.Drawing.Point(10, 190),
                Width = 240,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                Enabled = false,
            };

            enabledCheck = new CheckBox
            {
                Text = "Enabled",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 220),
                ForeColor = Color.White,
                Enabled = false
            };

            rotateCheck = new CheckBox
            {
                Text = "Track rotation",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 245),
                ForeColor = Color.White,
                Enabled = false
            };

            scaleCheck = new CheckBox
            {
                Text = "Track scale",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 270),
                ForeColor = Color.White,
                Enabled = false
            };

            deleteTrackerButton = new Button
            {
                Text = "Delete tracker",
                Size = new System.Drawing.Size(110, 28),
                Location = new System.Drawing.Point(10, 300),
                Enabled = false
            };

            trackerList.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                e.DrawBackground();
                var t = (Tracker)trackerList.Items[e.Index];

                using (var swatch = new SolidBrush(t.Color))
                    e.Graphics.FillRectangle(swatch, e.Bounds.X + 3, e.Bounds.Y + 4, 10, e.Bounds.Height - 8);

                using (var text = new SolidBrush(t.Enabled ? e.ForeColor : Color.Gray))
                    e.Graphics.DrawString(t.Name, e.Font, text, e.Bounds.X + 18, e.Bounds.Y + 2);

                e.DrawFocusRectangle();
            };

            trackerList.SelectedIndexChanged += (s, e) =>
            {
                if (isUpdatingUi) return;
                SelectTracker(trackerList.SelectedItem as Tracker);
            };

            trackerList.DoubleClick += (s, e) =>
            {
                if (selectedTracker != null && !isTracking)
                    SeekToFrame(selectedTracker.StartFrame);
            };

            nameBox.TextChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.Name = nameBox.Text;
                trackerList.Invalidate();
                timeline.Invalidate();
            };

            enabledCheck.CheckedChanged += (s, e) =>
            {
                timeline.Invalidate();
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.Enabled = enabledCheck.Checked;
                trackerList.Invalidate();
                videoPreview.Invalidate();
            };

            rotateCheck.CheckedChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.TrackRotation = rotateCheck.Checked;
            };

            scaleCheck.CheckedChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.TrackScale = scaleCheck.Checked;
            };

            deleteTrackerButton.Click += (s, e) =>
            {
                if (selectedTracker == null || isTracking) return;
                trackers.Remove(selectedTracker);
                SelectTracker(null);
                RefreshTrackerList();
                RefreshEffectPreview();
            };

            showEffectsCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(110, 4),
                Width = 140,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White
            };
            showEffectsCombo.Items.AddRange(new object[] { "Effects: selected", "Effects: all", "Effects: off" });
            showEffectsCombo.SelectedIndex = 0;
            showEffectsCombo.SelectedIndexChanged += (s, e) => RefreshEffectPreview();

            var effectLabel = new Label
            {
                Text = "Effect",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 345),
                ForeColor = Color.White
            };

            effectCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(10, 365),
                Width = 240,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                Enabled = false
            };
            effectCombo.Items.AddRange(new object[]
                { "None", "Pixelate", "Gaussian blur", "Box blur", "Solid colour" });
            effectCombo.SelectedIndex = 0;

            amountLabel = new Label
            {
                AutoSize = true,
                Location = new System.Drawing.Point(10, 397),
                ForeColor = Color.White,
                Visible = false
            };
            amountSlider = new TrackBar
            {
                Location = new System.Drawing.Point(5, 415),
                Width = 245,
                Height = 30,
                TickStyle = TickStyle.None,
                Minimum = 1,
                Maximum = 60,
                Visible = false
            };

            opacityLabel = new Label
            {
                AutoSize = true,
                Location = new System.Drawing.Point(10, 450),
                ForeColor = Color.White,
                Visible = false
            };
            opacitySlider = new TrackBar
            {
                Location = new System.Drawing.Point(5, 468),
                Width = 245,
                Height = 30,
                TickStyle = TickStyle.None,
                Minimum = 0,
                Maximum = 100,
                Value = 100,
                Visible = false
            };

            colourButton = new Button
            {
                Text = "Colour...",
                Size = new System.Drawing.Size(110, 28),
                Location = new System.Drawing.Point(10, 503),
                ForeColor = Color.White,
                Visible = false
            };

            effectCombo.SelectedIndexChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null) return;

                int idx = effectCombo.SelectedIndex;

                if (idx <= 0)
                    selectedTracker.Effects.Clear();
                else
                {
                    var type = (EffectType)(idx - 1);
                    if (selectedTracker.Effects.Count == 0)
                        selectedTracker.Effects.Add(new EffectLayer());

                    EffectLayer fx = selectedTracker.Effects[0];
                    fx.Type = type;
                    fx.Amount = EffectLayer.DefaultAmount(type);
                }

                isUpdatingUi = true;
                UpdateEffectPanel();
                isUpdatingUi = false;
                RefreshEffectPreview();
            };

            amountSlider.Scroll += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                if (isUpdatingUi || fx == null) return;
                fx.Amount = amountSlider.Value;
                UpdateEffectLabels(fx);
                RefreshEffectPreview();
            };

            opacitySlider.Scroll += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                if (isUpdatingUi || fx == null) return;
                fx.Opacity = opacitySlider.Value;
                UpdateEffectLabels(fx);
                RefreshEffectPreview();
            };

            colourButton.Click += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                if (fx == null) return;

                using (var dlg = new ColorDialog { Color = Color.FromArgb(fx.ColorArgb), FullOpen = true })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    fx.ColorArgb = dlg.Color.ToArgb();
                    colourButton.BackColor = dlg.Color;
                    RefreshEffectPreview();
                }
            };

            propertiesPanel.Controls.Add(showEffectsCombo);
            propertiesPanel.Controls.Add(effectLabel);
            propertiesPanel.Controls.Add(effectCombo);
            propertiesPanel.Controls.Add(amountLabel);
            propertiesPanel.Controls.Add(amountSlider);
            propertiesPanel.Controls.Add(opacityLabel);
            propertiesPanel.Controls.Add(opacitySlider);
            propertiesPanel.Controls.Add(colourButton);

            propertiesPanel.Controls.Add(propertiesLabel);
            propertiesPanel.Controls.Add(trackerList);
            propertiesPanel.Controls.Add(nameBox);
            propertiesPanel.Controls.Add(enabledCheck);
            propertiesPanel.Controls.Add(rotateCheck);
            propertiesPanel.Controls.Add(scaleCheck);
            propertiesPanel.Controls.Add(deleteTrackerButton);

            propertiesPanel.ClientSizeChanged += (s, e) => LayoutPropertiesPanel(propertiesPanel);
            LayoutPropertiesPanel(propertiesPanel);

            mainLayout.Controls.Add(propertiesPanel, 1, 0);

            // Timeline panel
            var timelinePanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(45, 45, 45),
                Margin = new Padding(5)
            };

            timeLabel = new Label
            {
                Text = "00:00 / 00:00",
                ForeColor = Color.White,
                Dock = DockStyle.Top,
                Height = 22,
                Padding = new Padding(6, 3, 0, 0)
            };

            timeline = new TimelineControl
            {
                Dock = DockStyle.Fill,
                Trackers = trackers
            };

            timeline.FrameRequested += f =>
            {
                if (currentVideo != null)
                    SeekToFrame(f);
            };

            timeline.TrackerSelected += t =>
            {
                if (!isTracking && t != selectedTracker)
                    SelectTracker(t);
            };

            timeline.TrackerChanged += () =>
            {
                RefreshEffectPreview();
                UpdatePropertiesPanel();
                trackerList.Invalidate();
                videoPreview.Invalidate();
            };

            // Fill control first, docked label last
            timelinePanel.Controls.Add(timeline);
            timelinePanel.Controls.Add(timeLabel);

            mainLayout.Controls.Add(timelinePanel, 0, 1);

            // Playback controls
            var playbackPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(45, 45, 45),
                Margin = new Padding(5)
            };

            var previousButton = new Button
            {
                Text = "|<",
                Size = new System.Drawing.Size(45, 32),
                Location = new System.Drawing.Point(10, 10)
            };

            playButton = new Button
            {
                Text = "Play",
                Size = new System.Drawing.Size(70, 32),
                Location = new System.Drawing.Point(60, 10)
            };

            var nextButton = new Button
            {
                Text = ">|",
                Size = new System.Drawing.Size(45, 32),
                Location = new System.Drawing.Point(135, 10)
            };

            previousButton.Click += (s, e) => SeekFrame(-1);

            playButton.Click += (s, e) => SetPlaying(!isPlaying);

            nextButton.Click += (s, e) => SeekFrame(1);

            playbackPanel.Controls.Add(previousButton);
            playbackPanel.Controls.Add(playButton);
            playbackPanel.Controls.Add(nextButton);

            frameCounter = new Label
            {
                Text = "Frame: 0",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 160),
                ForeColor = Color.White
            };

            playbackPanel.Controls.Add(frameCounter);

            trackBackButton = new Button
            {
                Text = "<< Track",
                Size = new System.Drawing.Size(80, 30),
                Location = new System.Drawing.Point(10, 55)
            };
            trackForwardButton = new Button
            {
                Text = "Track >>",
                Size = new System.Drawing.Size(80, 30),
                Location = new System.Drawing.Point(95, 55)
            };
            stopTrackButton = new Button
            {
                Text = "Stop",
                Size = new System.Drawing.Size(55, 30),
                Location = new System.Drawing.Point(180, 55),
                Enabled = false
            };
            markStopButton = new Button
            {
                Text = "Mark stop frame",
                Size = new System.Drawing.Size(140, 30),
                Location = new System.Drawing.Point(10, 92)
            };
            trackStatusLabel = new Label
            {
                Text = "",
                AutoSize = false,
                AutoEllipsis = true,
                Size = new System.Drawing.Size(270, 20),
                Location = new System.Drawing.Point(10, 130),
                ForeColor = Color.White
            };

            trackBackButton.Click += (s, e) => StartTracking(-1);
            trackForwardButton.Click += (s, e) => StartTracking(1);
            stopTrackButton.Click += (s, e) => { if (trackingCts != null) trackingCts.Cancel(); };
            markStopButton.Click += (s, e) =>
            {
                trackStopFrame = currentFrameIndex;
                trackStatusLabel.Text = "Stop marker: frame " + currentFrameIndex;
            };

            playbackPanel.Controls.Add(trackBackButton);
            playbackPanel.Controls.Add(trackForwardButton);
            playbackPanel.Controls.Add(stopTrackButton);
            playbackPanel.Controls.Add(markStopButton);
            playbackPanel.Controls.Add(trackStatusLabel);

            FormClosing += (s, e) =>
            {
                if (!ConfirmDiscard())
                {
                    e.Cancel = true;
                    return;
                }

                if (trackingCts != null)
                    trackingCts.Cancel();
            };

            mainLayout.Controls.Add(playbackPanel, 1, 1);



            currentFrame = new OpenCvSharp.Mat();

            playbackTimer = new System.Windows.Forms.Timer();
            playbackTimer.Interval = 33;
            playbackTimer.Tick += PlaybackTimer_Tick;
            playbackTimer.Start();
        }

        private void OpenVideo(object sender, EventArgs e)
        {
            if (isTracking || !ConfirmDiscard())
                return;

            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Filter = "Video Files|*.mp4;*.mkv;*.avi;*.mov|All Files|*.*";

                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                if (!LoadVideo(dialog.FileName))
                    return;
            }

            ResetProjectState();
            projectPath = null;
            lastSavedSnapshot = Snapshot();
            UpdateTitle();
        }

        // Opens the file and swaps the preview over to it. Returns false (changing nothing) on failure.
        private bool LoadVideo(string path)
        {
            var cap = new OpenCvSharp.VideoCapture(path, OpenCvSharp.VideoCaptureAPIs.FFMPEG);

            if (!cap.IsOpened())
            {
                cap.Dispose();
                MessageBox.Show("Unable to open video.");
                return false;
            }

            SetPlaying(false);

            if (videoCapture != null)
                videoCapture.Dispose();

            videoCapture = cap;

            currentVideo = new VideoFile
            {
                FilePath = path,
                FileName = Path.GetFileName(path)
            };

            videoFps = videoCapture.Get(OpenCvSharp.VideoCaptureProperties.Fps);
            if (videoFps <= 0)
                videoFps = 30;

            playbackTimer.Interval = 10;

            totalVideoFrames = (long)videoCapture.Get(
                OpenCvSharp.VideoCaptureProperties.FrameCount);

            timeline.TotalFrames = totalVideoFrames;
            timeline.CurrentFrame = 0;

            currentFrameIndex = 0;
            decoderNext = 0;
            frameCache.Clear();

            videoInfoLabel.Visible = false;
            videoPreview.Visible = true;

            SeekToFrame(0);
            return true;
        }

        private void ResetProjectState()
        {
            trackers.Clear();                 // the timeline shares this list, so never reassign it
            selectedTracker = null;
            nextTrackerId = 1;
            trackStopFrame = null;
            timeline.SelectedTracker = null;

            RefreshTrackerList();
            UpdatePropertiesPanel();
            RefreshEffectPreview();
            videoPreview.Invalidate();
        }

        private ProjectData BuildProject(bool includeFrame)
        {
            return new ProjectData
            {
                VideoPath = currentVideo.FilePath,
                VideoFrameCount = totalVideoFrames,
                VideoFps = videoFps,
                CurrentFrame = includeFrame ? currentFrameIndex : 0,
                NextTrackerId = nextTrackerId,
                ShowEffectsMode = showEffectsCombo.SelectedIndex,
                Trackers = trackers
            };
        }

        // Everything that matters except the playhead position
        private string Snapshot()
        {
            return currentVideo == null
                ? ""
                : ProjectFile.Serialize(BuildProject(false));
        }

        private bool IsDirty()
        {
            return currentVideo != null && Snapshot() != lastSavedSnapshot;
        }

        // True if it's OK to throw away the current work
        private bool ConfirmDiscard()
        {
            if (!IsDirty())
                return true;

            DialogResult r = MessageBox.Show(
                "Save changes to the current project?", "VideoCensor",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return SaveProject(false);
            return true;
        }

        private bool SaveProject(bool saveAs)
        {
            if (currentVideo == null)
            {
                MessageBox.Show("Open a video first.");
                return false;
            }

            if (isTracking)
                return false;

            string path = projectPath;

            if (saveAs || path == null)
            {
                using (var dlg = new SaveFileDialog())
                {
                    dlg.Filter = "VideoCensor project|*" + ProjectFile.Extension;
                    dlg.FileName = Path.GetFileNameWithoutExtension(currentVideo.FileName);
                    dlg.InitialDirectory = Path.GetDirectoryName(currentVideo.FilePath);

                    if (dlg.ShowDialog() != DialogResult.OK)
                        return false;

                    path = dlg.FileName;
                }
            }

            try
            {
                ProjectFile.Save(path, BuildProject(true));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not save the project:\n" + ex.Message);
                return false;
            }

            projectPath = path;
            lastSavedSnapshot = Snapshot();
            UpdateTitle();
            return true;
        }

        private void OpenProject()
        {
            if (isTracking || !ConfirmDiscard())
                return;

            string path;
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "VideoCensor project|*" + ProjectFile.Extension + "|All Files|*.*";
                if (dlg.ShowDialog() != DialogResult.OK)
                    return;
                path = dlg.FileName;
            }

            ProjectData data;
            try
            {
                data = ProjectFile.Load(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open the project:\n" + ex.Message);
                return;
            }

            string videoPath = ProjectFile.ResolveVideo(data, path);

            if (videoPath == null)
            {
                MessageBox.Show("The video for this project could not be found:\n" +
                                data.VideoPath + "\n\nPlease locate it.");

                using (var dlg = new OpenFileDialog())
                {
                    dlg.Filter = "Video Files|*.mp4;*.mkv;*.avi;*.mov|All Files|*.*";
                    if (dlg.ShowDialog() != DialogResult.OK)
                        return;
                    videoPath = dlg.FileName;
                }
            }

            if (!LoadVideo(videoPath))
                return;

            if (data.VideoFrameCount > 0 && data.VideoFrameCount != totalVideoFrames)
                MessageBox.Show("This video has a different frame count from the one the project " +
                                "was made with (" + data.VideoFrameCount + " vs " + totalVideoFrames +
                                "). Tracking data may not line up.");

            ResetProjectState();
            trackers.AddRange(data.Trackers);

            int maxId = 0;
            foreach (Tracker t in trackers)
                maxId = Math.Max(maxId, t.Id);
            nextTrackerId = Math.Max(data.NextTrackerId, maxId + 1);

            if (data.ShowEffectsMode >= 0 && data.ShowEffectsMode < showEffectsCombo.Items.Count)
                showEffectsCombo.SelectedIndex = data.ShowEffectsMode;

            RefreshTrackerList();
            SeekToFrame(data.CurrentFrame);

            projectPath = path;
            lastSavedSnapshot = Snapshot();
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            string name = projectPath != null
                ? Path.GetFileName(projectPath)
                : currentVideo != null ? currentVideo.FileName + " (unsaved project)" : "";

            Text = name.Length > 0 ? "VideoCensor - " + name : "VideoCensor";
        }

        //private void PlaybackTimer_Tick(object sender, EventArgs e)
        //{
        //    if (!isPlaying)
        //        return;

        //    double totalFrames = videoCapture.Get(
        //        OpenCvSharp.VideoCaptureProperties.FrameCount);

        //    if (currentFrameIndex >= totalFrames - 1)
        //    {
        //        SetPlaying(false);
        //        return;
        //    }

        //    DisplayNextFrame();
        //}

        //private void DisplayNextFrame()
        //{
        //    if (videoCapture == null)
        //        return;

        //    if (!videoCapture.Read(currentFrame) || currentFrame.Empty())
        //    {
        //        SetPlaying(false);

        //        MessageBox.Show(
        //            "Failed to decode frame.\n\n" +
        //            "Current frame: " + currentFrameIndex + "\n" +
        //            "Decoder position: " +
        //            videoCapture.Get(OpenCvSharp.VideoCaptureProperties.PosFrames) + "\n" +
        //            "Reported total frames: " + totalVideoFrames + "\n" +
        //            "FPS: " + videoFps);

        //        return;
        //    }

        //    currentFrameIndex = (long)videoCapture.Get(
        //        OpenCvSharp.VideoCaptureProperties.PosFrames) - 1;

        //    byte[] imageData = currentFrame.ToBytes(".bmp");

        //    using (var stream = new System.IO.MemoryStream(imageData))
        //    using (var bitmap = new Bitmap(stream))
        //    {
        //        var oldImage = videoPreview.Image;
        //        videoPreview.Image = new Bitmap(bitmap);

        //        if (oldImage != null)
        //            oldImage.Dispose();
        //    }

        //    frameCounter.Text = "Frame: " + currentFrameIndex;

        //    timeline.CurrentFrame = currentFrameIndex;

        //    double currentSeconds = currentFrameIndex / videoFps;
        //    double totalSeconds = totalVideoFrames / videoFps;

        //    timeLabel.Text = string.Format(
        //        "{0:00}:{1:00} / {2:00}:{3:00}",
        //        (int)currentSeconds / 60,
        //        (int)currentSeconds % 60,
        //        (int)totalSeconds / 60,
        //        (int)totalSeconds % 60);

        //    videoPreview.Invalidate();
        //}

        //private void SeekFrame(int offset)
        //{
        //    if (videoCapture == null)
        //        return;

        //    SetPlaying(false);

        //    double totalFrames = videoCapture.Get(
        //        OpenCvSharp.VideoCaptureProperties.FrameCount);

        //    long targetFrame = currentFrameIndex + offset;

        //    if (targetFrame < 0)
        //        targetFrame = 0;

        //    if (targetFrame >= totalFrames)
        //        targetFrame = (long)totalFrames - 1;

        //    videoCapture.Set(
        //        OpenCvSharp.VideoCaptureProperties.PosFrames,
        //        targetFrame);

        //    DisplayNextFrame();
        //}

        //private void TimelineSlider_Scroll(object sender, EventArgs e)
        //{
        //    if (isUpdatingTimeline || videoCapture == null)
        //        return;

        //    SeekToFrame(timelineSlider.Value);
        //}

        //private void SeekToFrame(long targetFrame)
        //{
        //    if (videoCapture == null)
        //        return;

        //    SetPlaying(false);

        //    targetFrame = Math.Max(0, Math.Min(
        //        targetFrame, totalVideoFrames - 1));

        //    videoCapture.Set(
        //        OpenCvSharp.VideoCaptureProperties.PosFrames,
        //        targetFrame);

        //    DisplayNextFrame();
        //}


        private void VideoPreview_MouseDown(object sender, MouseEventArgs e)
        {
            if (isTracking)
                return;

            if (e.Button != MouseButtons.Left || currentFrame == null ||
                currentFrame.Empty())
                return;

            RectangleF display = GetVideoDisplayRect();
            PointF videoPoint = ControlToVideo(e.Location);

            // Handles of the selected tracker first (rotate handle has priority)
            if (selectedTracker != null)
            {
                TrackerRegion? region = selectedTracker.GetDisplayRegionAt(currentFrameIndex);

                if (region.HasValue)
                {
                    PointF[] hp = GetHandlePoints(region.Value);

                    for (int i = hp.Length - 1; i >= 0; i--)
                    {
                        if (HandleRect(hp[i]).Contains(e.Location))
                        {
                            activeResizeHandle = i;
                            originalRegion = region.Value;
                            moveStart = videoPoint;
                            return;
                        }
                    }
                }
            }

            // Tracker body: topmost (last in list) first
            for (int i = trackers.Count - 1; i >= 0; i--)
            {
                Tracker tracker = trackers[i];
                TrackerRegion? region = tracker.GetDisplayRegionAt(currentFrameIndex);

                if (!region.HasValue)
                    continue;

                if (region.Value.Contains(videoPoint))
                {
                    SelectTracker(tracker);
                    isMovingTracker = true;
                    moveStart = videoPoint;
                    originalRegion = region.Value;
                    return;
                }
            }

            // Empty space. If the selected tracker has no region on this frame,
            // the drag redefines it (Shift forces a brand new tracker instead).
            redefiningSelected =
                selectedTracker != null &&
                selectedTracker.Enabled &&
                (ModifierKeys & Keys.Shift) == 0 &&
                !selectedTracker.GetDisplayRegionAt(currentFrameIndex).HasValue;

            if (!redefiningSelected)
                SelectTracker(null);

            if (display.Contains(e.Location))
            {
                isDrawingTracker = true;
                drawStart = e.Location;
                drawRectangle = Rectangle.Empty;
            }
            else
            {
                redefiningSelected = false;
            }

            videoPreview.Invalidate();
        }


        private void VideoPreview_MouseMove(object sender, MouseEventArgs e)
        {
            if (currentFrame == null || currentFrame.Empty())
                return;

            if (activeResizeHandle >= 0 && selectedTracker != null)
            {
                PointF p = ClampToVideo(ControlToVideo(e.Location));
                TrackerRegion edited;

                if (activeResizeHandle == 4)
                {
                    // Rotate handle: angle from the centre to the mouse (handle sits "above" the region)
                    float angle = (float)(Math.Atan2(
                        p.Y - originalRegion.CenterY,
                        p.X - originalRegion.CenterX) * 180.0 / Math.PI) + 90f;

                    if ((ModifierKeys & Keys.Shift) != 0)
                        angle = (float)(Math.Round(angle / 15.0) * 15.0);

                    edited = originalRegion;
                    edited.Rotation = angle;
                }
                else
                {
                    edited = ResizeRegion(originalRegion, p, activeResizeHandle);
                }

                selectedTracker.SetKeyframe(
                    currentFrameIndex, edited, KeyframeSource.Manual);
                RefreshEffectPreview();

                videoPreview.Invalidate();
                return;
            }

            if (isMovingTracker && selectedTracker != null)
            {
                PointF p = ControlToVideo(e.Location);

                TrackerRegion moved = originalRegion;
                moved.CenterX = originalRegion.CenterX + (p.X - moveStart.X);
                moved.CenterY = originalRegion.CenterY + (p.Y - moveStart.Y);

                moved.CenterX = Math.Clamp(moved.CenterX, moved.Width / 2f, currentFrame.Width - moved.Width / 2f);
                moved.CenterY = Math.Clamp(moved.CenterY, moved.Height / 2f, currentFrame.Height - moved.Height / 2f);

                selectedTracker.SetKeyframe(
                    currentFrameIndex, moved, KeyframeSource.Manual);
                RefreshEffectPreview();

                videoPreview.Invalidate();
                return;
            }

            if (!isDrawingTracker)
                return;

            int x = Math.Min(drawStart.X, e.X);
            int y = Math.Min(drawStart.Y, e.Y);

            drawRectangle = new Rectangle(
                x, y,
                Math.Abs(e.X - drawStart.X),
                Math.Abs(e.Y - drawStart.Y));

            videoPreview.Invalidate();
        }


        private void VideoPreview_MouseUp(object sender, MouseEventArgs e)
        {
            timeline.Invalidate();
            if (activeResizeHandle >= 0)
            {
                activeResizeHandle = -1;
                return;
            }

            if (isMovingTracker)
            {
                isMovingTracker = false;
                return;
            }

            if (!isDrawingTracker)
                return;

            isDrawingTracker = false;
            bool redefine = redefiningSelected;
            redefiningSelected = false;

            if (drawRectangle.Width < 5 || drawRectangle.Height < 5)
            {
                videoPreview.Invalidate();
                return;
            }

            PointF p1 = ControlToVideo(drawRectangle.Location);
            PointF p2 = ControlToVideo(new System.Drawing.Point(
                drawRectangle.Right, drawRectangle.Bottom));

            int left = Math.Max(0, (int)Math.Round(p1.X));
            int top = Math.Max(0, (int)Math.Round(p1.Y));
            int right = Math.Min(currentFrame.Width, (int)Math.Round(p2.X));
            int bottom = Math.Min(currentFrame.Height, (int)Math.Round(p2.Y));

            if (right - left < 5 || bottom - top < 5)
            {
                videoPreview.Invalidate();
                return;
            }

            TrackerRegion drawn = TrackerRegion.FromRect(
                left, top, right - left, bottom - top);

            if (redefine && selectedTracker != null)
            {
                ApplyManualRegion(selectedTracker, currentFrameIndex, drawn);
                RefreshEffectPreview();
                videoPreview.Invalidate();
                return;
            }

            int id = nextTrackerId++;

            Tracker tracker = new Tracker
            {
                Id = id,
                Name = "Tracker " + id,
                StartFrame = currentFrameIndex,
                EndFrame = totalVideoFrames - 1,
                Color = GetTrackerColor(id)
            };

            tracker.SetKeyframe(currentFrameIndex, drawn, KeyframeSource.Manual);

            trackers.Add(tracker);
            RefreshTrackerList();
            SelectTracker(tracker);
        }


        private void VideoPreview_Paint(object sender, PaintEventArgs e)
        {
            RectangleF disp = GetVideoDisplayRect();
            if (disp.IsEmpty)
                return;

            // While tracking, show the live preview frame instead of the decoded one
            bool showPreview = isTracking && trackPreviewBitmap != null;
            Bitmap src = showPreview ? trackPreviewBitmap : frameBitmap;
            long viewFrame = showPreview ? trackPreviewFrame : currentFrameIndex;

            if (src != null)
            {
                Graphics g = e.Graphics;
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = (isPlaying || isTracking || isMovingTracker || activeResizeHandle >= 0)
      ? InterpolationMode.Low : InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(src, disp,
                    new RectangleF(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
                g.CompositingMode = CompositingMode.SourceOver;
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }

            foreach (Tracker tracker in trackers)
            {
                TrackerRegion? region = tracker.GetDisplayRegionAt(viewFrame);

                if (!region.HasValue)
                    continue;

                PointF[] corners = Array.ConvertAll(
                    region.Value.GetCorners(), VideoToControl);

                using (Pen pen = new Pen(
                    tracker.Color,
                    tracker == selectedTracker ? 3 : 2))
                {
                    if (!tracker.IsSolidAt(viewFrame))
                        pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;

                    e.Graphics.DrawPolygon(pen, corners);
                }

                using (var font = new Font("Segoe UI", 8.5f,
    tracker == selectedTracker ? FontStyle.Bold : FontStyle.Regular))
                using (var brush = new SolidBrush(tracker.Color))
                {
                    e.Graphics.DrawString(tracker.Name, font, Brushes.Black, corners[0].X + 1, corners[0].Y - 15);
                    e.Graphics.DrawString(tracker.Name, font, brush, corners[0].X, corners[0].Y - 16);
                }

                if (tracker == selectedTracker && !isTracking)
                {
                    PointF[] hp = GetHandlePoints(region.Value);

                    PointF topMid = new PointF(
                        (hp[0].X + hp[1].X) / 2f, (hp[0].Y + hp[1].Y) / 2f);
                    e.Graphics.DrawLine(Pens.White, topMid, hp[4]);

                    for (int i = 0; i < 4; i++)
                    {
                        Rectangle h = HandleRect(hp[i]);
                        e.Graphics.FillRectangle(Brushes.White, h);
                        e.Graphics.DrawRectangle(Pens.Black, h);
                    }

                    Rectangle rh = HandleRect(hp[4]);
                    e.Graphics.FillEllipse(Brushes.White, rh);
                    e.Graphics.DrawEllipse(Pens.Black, rh);
                }
            }

            if (isDrawingTracker && !drawRectangle.IsEmpty)
            {
                // Tracker colour = you are adding to that tracker; white = brand new tracker
                Color drawColor = redefiningSelected && selectedTracker != null
                    ? selectedTracker.Color : Color.White;

                using (Pen pen = new Pen(drawColor, 2))
                    e.Graphics.DrawRectangle(pen, drawRectangle);
            }

            // Status hint: what will a drag do right now?
            if (!isTracking && !isDrawingTracker && !isMovingTracker && activeResizeHandle < 0)
            {
                string hint;

                if (selectedTracker == null)
                    hint = "Drag on the video to create a new tracker";
                else if (selectedTracker.Enabled &&
                         !selectedTracker.GetDisplayRegionAt(currentFrameIndex).HasValue)
                    hint = "Drag to add a region to \"" + selectedTracker.Name +
                           "\" on this frame   (Shift = new tracker)";
                else
                    hint = "Editing \"" + selectedTracker.Name +
                           "\"   -   drag empty space to create a new tracker";

                using (var font = new Font("Segoe UI", 9f))
                {
                    SizeF size = e.Graphics.MeasureString(hint, font);
                    RectangleF d = GetVideoDisplayRect();
                    var bar = new RectangleF(d.X + 6, d.Bottom - size.Height - 10,
                                             size.Width + 8, size.Height + 4);

                    using (var back = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
                        e.Graphics.FillRectangle(back, bar);

                    e.Graphics.DrawString(hint, font, Brushes.White, bar.X + 4, bar.Y + 2);
                }
            }
        }

        private async void StartTracking(int direction)
        {
            TrackerRegion? start = selectedTracker.GetDisplayRegionAt(currentFrameIndex);

            if (!start.HasValue)
            {
                MessageBox.Show("Select a tracker that has a region on this frame.");
                return;
            }

            Tracker tracker = selectedTracker;

            // Tracking from a dashed/lost frame: commit the box as a keyframe first
            if (!tracker.IsSolidAt(currentFrameIndex))
                ApplyManualRegion(tracker, currentFrameIndex, start.Value);

            long startFrame = currentFrameIndex;
            string path = currentVideo.FilePath;
            long total = totalVideoFrames;

            // Only use the stop marker if it lies in the direction of travel
            long? stop = null;
            if (trackStopFrame.HasValue &&
                (direction > 0 ? trackStopFrame.Value > startFrame
                               : trackStopFrame.Value < startFrame))
                stop = trackStopFrame;

            // Snapshot manual keyframes so the background thread never touches the tracker
            var keyframes = new HashSet<long>(
                tracker.Frames
                    .Where(kv => kv.Value.Source == KeyframeSource.Manual && !kv.Value.Lost)
                    .Select(kv => kv.Key));

            bool trackRot = tracker.TrackRotation;
            bool trackScl = tracker.TrackScale;

            trackingCts = new CancellationTokenSource();
            CancellationToken token = trackingCts.Token;
            SetTrackingUi(true);

            var progress = new Progress<TrackProgress>(p =>
            {
                tracker.SetKeyframe(p.Frame, p.Region, KeyframeSource.Tracked);
                if (p.Frame < tracker.StartFrame) tracker.StartFrame = p.Frame;
                if (p.Frame > tracker.EndFrame) tracker.EndFrame = p.Frame;

                // Only some reports carry a preview image, which keeps the UI responsive
                if (p.PreviewJpeg != null)
                {
                    SetTrackPreview(p.PreviewJpeg, p.Frame);
                    trackStatusLabel.Text = "Tracking... frame " + p.Frame;
                    timeline.CurrentFrame = p.Frame;
                    videoPreview.Invalidate();
                }
            });

            TrackResult result;

            try
            {
                result = await Task.Run(() => RegionTracker.Run(
      path, start.Value, startFrame, direction, stop,
      keyframes, trackRot, trackScl, total, token, progress));
            }
            catch (Exception ex)
            {
                result = new TrackResult
                {
                    Reason = TrackStopReason.Error,
                    Message = ex.Message,
                    LastGoodFrame = startFrame,
                    EventFrame = startFrame
                };
            }

            if (result.Reason == TrackStopReason.Lost)
                ApplyLost(tracker, result.EventFrame, direction,
                    tracker.GetRegionAt(result.LastGoodFrame) ?? start.Value);

            trackStopFrame = null;
            trackingCts.Dispose();
            trackingCts = null;
            SetTrackingUi(false);

            switch (result.Reason)
            {
                case TrackStopReason.Lost:
                    trackStatusLabel.Text = "Tracking lost at frame " + result.EventFrame;
                    break;
                case TrackStopReason.ReachedKeyframe:
                    trackStatusLabel.Text = "Stopped at keyframe " + result.EventFrame;
                    break;
                case TrackStopReason.ReachedStopFrame:
                    trackStatusLabel.Text = "Reached stop frame";
                    break;
                case TrackStopReason.ReachedEnd:
                    trackStatusLabel.Text = "Reached end of video";
                    break;
                case TrackStopReason.Cancelled:
                    trackStatusLabel.Text = "Stopped";
                    break;
                default:
                    trackStatusLabel.Text = "Error: " + result.Message;
                    break;
            }

            if (trackPreviewBitmap != null)
            {
                trackPreviewBitmap.Dispose();
                trackPreviewBitmap = null;
            }

            // After a loss, land on the lost frame: it shows the dashed box,
            // ready to correct or to press Track again
            SeekToFrame(result.Reason == TrackStopReason.Lost
                ? result.EventFrame
                : result.LastGoodFrame);
        }

        private void ApplyLost(Tracker tracker, long lostFrame, int direction, TrackerRegion held)
        {
            long first = lostFrame;

            if (direction < 0)
            {
                // Backwards: the lost span starts just after the nearest earlier data
                long prevKey = -1;
                foreach (long k in tracker.Frames.Keys)
                    if (k < lostFrame && k > prevKey)
                        prevKey = k;

                if (prevKey >= 0)
                    first = prevKey + 1;
            }

            tracker.MarkLostRange(first, first, held);

            // Make sure the lost frame is inside the active range so it can be drawn
            if (first < tracker.StartFrame) tracker.StartFrame = first;
            if (first > tracker.EndFrame) tracker.EndFrame = first;
        }

        private void SetTrackingUi(bool busy)
        {
            timeline.ReadOnly = busy;
            isTracking = busy;
            trackBackButton.Enabled = !busy;
            trackForwardButton.Enabled = !busy;
            markStopButton.Enabled = !busy;
            stopTrackButton.Enabled = busy;
            trackerList.Enabled = !busy;
            UpdatePropertiesPanel();
        }

        private PointF VideoToControl(PointF p)
        {
            RectangleF d = GetVideoDisplayRect();
            float scale = d.Width / currentFrame.Width;
            return new PointF(d.X + p.X * scale, d.Y + p.Y * scale);
        }

        private Color GetTrackerColor(int id)
        {
            Color[] colors =
            {
        Color.Lime,
        Color.Cyan,
        Color.Magenta,
        Color.Yellow,
        Color.Orange,
        Color.DeepSkyBlue,
        Color.HotPink
    };

            return colors[(id - 1) % colors.Length];
        }

        //private Rectangle[] GetResizeHandles(RectangleF r)
        //{
        //    int h = HandleSize;
        //    int left = (int)Math.Round(r.Left);
        //    int top = (int)Math.Round(r.Top);
        //    int right = (int)Math.Round(r.Right);
        //    int bottom = (int)Math.Round(r.Bottom);

        //    return new Rectangle[]
        //    {
        //new Rectangle(left - h / 2, top - h / 2, h, h),
        //new Rectangle(right - h / 2, top - h / 2, h, h),
        //new Rectangle(left - h / 2, bottom - h / 2, h, h),
        //new Rectangle(right - h / 2, bottom - h / 2, h, h)
        //    };
        //}

        //    private TrackerRegion ResizeRegion(
        //TrackerRegion original, float dx, float dy, int handle)
        //    {
        //        float left = original.CenterX - original.Width / 2f;
        //        float top = original.CenterY - original.Height / 2f;
        //        float right = left + original.Width;
        //        float bottom = top + original.Height;

        //        if (handle == 0 || handle == 2) left += dx;
        //        if (handle == 1 || handle == 3) right += dx;
        //        if (handle == 0 || handle == 1) top += dy;
        //        if (handle == 2 || handle == 3) bottom += dy;

        //        if (right - left < 5 || bottom - top < 5)
        //            return original;

        //        TrackerRegion result = TrackerRegion.FromRect(
        //            left, top, right - left, bottom - top);
        //        result.Rotation = original.Rotation;
        //        result.Shape = original.Shape;
        //        return result;
        //    }

        //private OpenCvSharp.Rect ResizeRegion(
        //    OpenCvSharp.Rect original,
        //    int dx,
        //    int dy,
        //    int handle)
        //{
        //    int left = original.X;
        //    int top = original.Y;
        //    int right = original.X + original.Width;
        //    int bottom = original.Y + original.Height;

        //    if (handle == 0 || handle == 2)
        //        left += dx;

        //    if (handle == 1 || handle == 3)
        //        right += dx;

        //    if (handle == 0 || handle == 1)
        //        top += dy;

        //    if (handle == 2 || handle == 3)
        //        bottom += dy;

        //    if (right - left < 5 || bottom - top < 5)
        //        return original;

        //    return new OpenCvSharp.Rect(
        //        left, top, right - left, bottom - top);
        //}

        private void SetTrackPreview(byte[] jpeg, long frame)
        {
            Bitmap fresh;
            using (var ms = new System.IO.MemoryStream(jpeg))
            using (var bmp = new Bitmap(ms))
                fresh = new Bitmap(bmp);

            Bitmap old = trackPreviewBitmap;
            trackPreviewBitmap = fresh;
            trackPreviewFrame = frame;
            if (old != null) old.Dispose();
        }

        private RectangleF GetVideoDisplayRect()
        {
            if (currentFrame == null || currentFrame.Empty())
                return RectangleF.Empty;

            float scale = Math.Min(
                (float)videoPreview.ClientSize.Width / currentFrame.Width,
                (float)videoPreview.ClientSize.Height / currentFrame.Height);

            float w = currentFrame.Width * scale;
            float h = currentFrame.Height * scale;

            return new RectangleF(
                (videoPreview.ClientSize.Width - w) / 2f,
                (videoPreview.ClientSize.Height - h) / 2f,
                w, h);
        }

        private PointF ControlToVideo(System.Drawing.Point p)
        {
            RectangleF d = GetVideoDisplayRect();
            float scale = d.Width / currentFrame.Width;
            return new PointF((p.X - d.X) / scale, (p.Y - d.Y) / scale);
        }

        private PointF ClampToVideo(PointF p)
        {
            return new PointF(
                Math.Clamp(p.X, 0, currentFrame.Width),
                Math.Clamp(p.Y, 0, currentFrame.Height));
        }

        //private RectangleF RegionToControlRect(TrackerRegion r)
        //{
        //    RectangleF d = GetVideoDisplayRect();
        //    float scale = d.Width / currentFrame.Width;

        //    return new RectangleF(
        //        d.X + (r.CenterX - r.Width / 2f) * scale,
        //        d.Y + (r.CenterY - r.Height / 2f) * scale,
        //        r.Width * scale,
        //        r.Height * scale);
        //}

        private void SelectTracker(Tracker t)
        {
            selectedTracker = t;
            timeline.SelectedTracker = t;
            UpdatePropertiesPanel();
            RefreshEffectPreview();
            videoPreview.Invalidate();
        }

        private void RefreshTrackerList()
        {
            timeline.Invalidate();
            isUpdatingUi = true;
            trackerList.Items.Clear();
            foreach (Tracker t in trackers)
                trackerList.Items.Add(t);
            trackerList.SelectedItem = selectedTracker;
            isUpdatingUi = false;
        }

        private void UpdatePropertiesPanel()
        {
            isUpdatingUi = true;

            bool has = selectedTracker != null;
            trackerList.SelectedItem = selectedTracker;

            nameBox.Enabled = enabledCheck.Enabled = rotateCheck.Enabled =
                scaleCheck.Enabled = deleteTrackerButton.Enabled = has && !isTracking;

            nameBox.Text = has ? selectedTracker.Name : "";
            enabledCheck.Checked = has && selectedTracker.Enabled;
            rotateCheck.Checked = has && selectedTracker.TrackRotation;
            scaleCheck.Checked = has && selectedTracker.TrackScale;

            UpdateEffectPanel();
            isUpdatingUi = false;
        }

        // Manual region on a frame, extending the tracker's range if needed.
        // Any skipped frames are marked lost rather than filled with a held region.
        private void ApplyManualRegion(Tracker t, long frame, TrackerRegion region)
        {
            long oldStart = t.StartFrame, oldEnd = t.EndFrame;

            if (frame > oldEnd)
            {
                if (frame > oldEnd + 1) t.MarkLostRange(oldEnd + 1, oldEnd + 1);
                t.EndFrame = frame;
            }
            else if (frame < oldStart)
            {
                if (frame + 1 < oldStart) t.MarkLostRange(frame + 1, frame + 1);
                t.StartFrame = frame;
            }

            t.SetKeyframe(frame, region, KeyframeSource.Manual);
        }

        // ---- Handles: 0=TL 1=TR 2=BR 3=BL (same order as GetCorners), 4=rotate ----

        private PointF[] GetHandlePoints(TrackerRegion region)
        {
            PointF[] c = Array.ConvertAll(region.GetCorners(), VideoToControl);

            PointF top = new PointF((c[0].X + c[1].X) / 2f, (c[0].Y + c[1].Y) / 2f);
            PointF mid = new PointF((c[0].X + c[2].X) / 2f, (c[0].Y + c[2].Y) / 2f);

            float dx = top.X - mid.X, dy = top.Y - mid.Y;
            float len = Math.Max(1f, (float)Math.Sqrt(dx * dx + dy * dy));

            PointF rotate = new PointF(top.X + dx / len * 25f, top.Y + dy / len * 25f);

            return new[] { c[0], c[1], c[2], c[3], rotate };
        }

        private Rectangle HandleRect(PointF p)
        {
            return new Rectangle(
                (int)(p.X - HandleSize / 2f), (int)(p.Y - HandleSize / 2f),
                HandleSize, HandleSize);
        }

        // Corner drag: the opposite corner stays fixed, works at any rotation
        private TrackerRegion ResizeRegion(TrackerRegion o, PointF mouse, int handle)
        {
            PointF fixedPt = o.GetCorners()[(handle + 2) % 4];

            double r = o.Rotation * Math.PI / 180.0;
            float cos = (float)Math.Cos(r), sin = (float)Math.Sin(r);

            float sx = (handle == 1 || handle == 2) ? 1f : -1f;
            float sy = (handle == 2 || handle == 3) ? 1f : -1f;

            float dx = mouse.X - fixedPt.X, dy = mouse.Y - fixedPt.Y;
            float w = Math.Max(5f, (dx * cos + dy * sin) * sx);
            float h = Math.Max(5f, (-dx * sin + dy * cos) * sy);

            // Vector from the fixed corner to the dragged corner
            float vx = sx * w * cos - sy * h * sin;
            float vy = sx * w * sin + sy * h * cos;

            TrackerRegion result = o;
            result.CenterX = fixedPt.X + vx / 2f;
            result.CenterY = fixedPt.Y + vy / 2f;
            result.Width = w;
            result.Height = h;
            return result;
        }

        private void SetPlaying(bool play)
        {
            if (play && (videoCapture == null || currentFrame.Empty() || isTracking))
                return;

            bool was = isPlaying;
            isPlaying = play;
            playButton.Text = play ? "Pause" : "Play";

            if (play)
            {
                playStartFrame = currentFrameIndex;
                playClock.Restart();
            }
            else
            {
                playClock.Stop();
                if (was) timeline.CurrentFrame = currentFrameIndex;
            }
        }

        private void PlaybackTimer_Tick(object sender, EventArgs e)
        {
            if (!isPlaying || videoCapture == null)
                return;

            long target = playStartFrame + (long)(playClock.Elapsed.TotalSeconds * videoFps);
            target = Math.Min(target, totalVideoFrames - 1);

            if (target <= currentFrameIndex)
            {
                if (currentFrameIndex >= totalVideoFrames - 1)
                    SetPlaying(false);
                return;
            }

            // Too far behind: slow down rather than seek (seeking is the expensive part)
            if (target - currentFrameIndex > 8)
            {
                playStartFrame = currentFrameIndex;
                playClock.Restart();
                target = currentFrameIndex + 1;
            }

            if (!DecodeFrame(target))
            {
                SetPlaying(false);
                ReportDecodeFailure(target);
                return;
            }

            ShowCurrentFrame();
        }

        private void SeekFrame(int offset)
        {
            SeekToFrame(currentFrameIndex + offset);
        }

        private void SeekToFrame(long targetFrame)
        {
            if (videoCapture == null)
                return;

            SetPlaying(false);
            targetFrame = Math.Max(0, Math.Min(targetFrame, totalVideoFrames - 1));

            if (frameCache.TryCopyTo(targetFrame, currentFrame))
            {
                currentFrameIndex = targetFrame;
                ShowCurrentFrame();
                return;
            }

            if (!DecodeFrame(targetFrame))
            {
                ReportDecodeFailure(targetFrame);
                return;
            }

            ShowCurrentFrame();
        }

        // Decodes 'target' into currentFrame. Short forward jumps skip frames with Grab()
        // (decode without colour conversion); anything else seeks.
        private bool DecodeFrame(long target)
        {
            if (target != decoderNext)
            {
                if (target > decoderNext && target - decoderNext <= 24)
                {
                    for (long i = decoderNext; i < target; i++)
                        if (!videoCapture.Grab()) break;
                }
                else
                {
                    videoCapture.Set(OpenCvSharp.VideoCaptureProperties.PosFrames, target);
                }
            }

            if (!videoCapture.Read(currentFrame) || currentFrame.Empty())
            {
                decoderNext = -1;
                return false;
            }

            long actual = (long)videoCapture.Get(
                OpenCvSharp.VideoCaptureProperties.PosFrames) - 1;

            currentFrameIndex = actual;
            decoderNext = actual + 1;
            frameCache.Add(actual, currentFrame);
            return true;
        }

        private void ShowCurrentFrame()
        {
            UpdateFrameBitmap();
            frameCounter.Text = "Frame: " + currentFrameIndex + " / " + (totalVideoFrames - 1);

            // The timeline is the costly repaint, so it only follows every 4th frame in playback
            if (!isPlaying || (currentFrameIndex & 3) == 0)
                timeline.CurrentFrame = currentFrameIndex;

            double cs = currentFrameIndex / videoFps;
            double ts = totalVideoFrames / videoFps;
            timeLabel.Text = string.Format("{0:00}:{1:00} / {2:00}:{3:00}",
                (int)cs / 60, (int)cs % 60, (int)ts / 60, (int)ts % 60);

            videoPreview.Invalidate();
            videoPreview.Update();
        }

        private void UpdateFrameBitmap()
        {
            if (currentFrame.Empty() || currentFrame.Type() != MatType.CV_8UC3)
                return;

            // Effects go onto a copy, never the decoded frame (tracking and the cache need the original)
            Mat composed = null;
            lastRenderHadEffects = false;

            try
            {
                foreach (Tracker t in trackers)
                {
                    if (!ShouldShowEffects(t) || !t.IsSolidAt(currentFrameIndex))
                        continue;

                    TrackerRegion? region = t.GetRegionAt(currentFrameIndex);
                    if (!region.HasValue)
                        continue;

                    if (composed == null)
                        composed = currentFrame.Clone();

                    EffectRenderer.Apply(composed, region.Value, t.Effects);
                    lastRenderHadEffects = true;
                }

                Mat src = composed ?? currentFrame;
                int w = src.Width, h = src.Height;

                if (frameBitmap == null || frameBitmap.Width != w || frameBitmap.Height != h)
                {
                    if (frameBitmap != null) frameBitmap.Dispose();
                    frameBitmap = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                    rowBuffer = new byte[w * 3];
                }

                BitmapData bd = frameBitmap.LockBits(new Rectangle(0, 0, w, h),
                    ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    long srcStep = src.Step();
                    IntPtr ptr = src.Data;

                    for (int y = 0; y < h; y++)
                    {
                        Marshal.Copy(IntPtr.Add(ptr, (int)(y * srcStep)), rowBuffer, 0, rowBuffer.Length);
                        Marshal.Copy(rowBuffer, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), rowBuffer.Length);
                    }
                }
                finally
                {
                    frameBitmap.UnlockBits(bd);
                }
            }
            finally
            {
                if (composed != null) composed.Dispose();
            }
        }

        private void ReportDecodeFailure(long target)
        {
            MessageBox.Show(
                "Failed to decode frame.\n\n" +
                "Requested frame: " + target + "\n" +
                "Decoder position: " +
                videoCapture.Get(OpenCvSharp.VideoCaptureProperties.PosFrames) + "\n" +
                "Reported total frames: " + totalVideoFrames + "\n" +
                "FPS: " + videoFps);
        }

        private EffectLayer CurrentEffect =>
    selectedTracker != null && selectedTracker.Effects.Count > 0
        ? selectedTracker.Effects[0] : null;

        private bool ShouldShowEffects(Tracker t)
        {
            if (t == null || !t.Enabled || t.Effects.Count == 0)
                return false;

            switch (showEffectsCombo.SelectedIndex)
            {
                case 1: return true;                 // all
                case 2: return false;                // off
                default: return t == selectedTracker; // selected only
            }
        }

        // Re-renders the frame bitmap if effects are, or just were, on screen
        private void RefreshEffectPreview()
        {
            if (currentFrame == null || currentFrame.Empty() || isTracking)
                return;

            if (!trackers.Any(ShouldShowEffects) && !lastRenderHadEffects)
                return;

            UpdateFrameBitmap();
            videoPreview.Invalidate();
        }

        private void UpdateEffectLabels(EffectLayer fx)
        {
            amountLabel.Text = (fx.Type == EffectType.Pixelate ? "Block size: " : "Blur radius: ")
                               + fx.Amount;
            opacityLabel.Text = "Opacity: " + fx.Opacity + "%";
        }

        // Call with isUpdatingUi already true
        private void UpdateEffectPanel()
        {
            EffectLayer fx = CurrentEffect;
            bool on = fx != null;
            bool solid = on && fx.Type == EffectType.SolidColour;

            effectCombo.Enabled = selectedTracker != null && !isTracking;
            effectCombo.SelectedIndex = on ? (int)fx.Type + 1 : 0;

            amountLabel.Visible = amountSlider.Visible = on && !solid;
            opacityLabel.Visible = opacitySlider.Visible = on;
            colourButton.Visible = solid;

            if (!on) return;

            if (!solid)
            {
                amountSlider.Minimum = fx.Type == EffectType.Pixelate ? 2 : 1;
                amountSlider.Maximum = fx.Type == EffectType.Pixelate ? 100 : 60;
                amountSlider.Value = Math.Max(amountSlider.Minimum,
                    Math.Min(amountSlider.Maximum, fx.Amount));
            }

            opacitySlider.Value = Math.Max(0, Math.Min(100, fx.Opacity));
            colourButton.BackColor = Color.FromArgb(fx.ColorArgb);
            UpdateEffectLabels(fx);
        }

        private void LayoutPropertiesPanel(Panel p)
        {
            int w = Math.Max(120, p.ClientSize.Width - 24);   // 10px left, 14px right

            trackerList.Width = w;
            nameBox.Width = w;
            effectCombo.Width = w;
            amountSlider.Width = w;
            opacitySlider.Width = w;
            showEffectsCombo.Width = Math.Max(80, p.ClientSize.Width - showEffectsCombo.Left - 14);
        }

        private ToolStripMenuItem MakeMenuItem(string text, Keys shortcut, EventHandler handler)
        {
            var item = new ToolStripMenuItem(text, null, handler);
            if (shortcut != Keys.None)
                item.ShortcutKeys = shortcut;
            return item;
        }

    }
}



