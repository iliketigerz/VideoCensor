
using OpenCvSharp;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static VideoCensor.TrackerRegion;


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

        private ComboBox trackPresetCombo;
        private Button trackAdvancedButton;

        private Button trackBackOneButton, trackForwardOneButton;
        private Button jumpStartButton, jumpEndButton, removeKeyframeButton;

        private ComboBox kindCombo;

        private UndoHistory history = new UndoHistory();
        private System.Windows.Forms.Timer commitTimer;
        private string pendingLabel;
        private bool restoring;
        private ToolStripMenuItem undoItem, redoItem;

        //private CheckBox maskCheck;
        //private ComboBox maskModeCombo;
        //private ListBox maskList;
        //private Button maskAddButton, maskPickButton, maskRemoveButton;
        //private Label maskToleranceLabel;
        //private TrackBar maskToleranceSlider;
        private bool pickingColour;
        private ColourMaskPanel maskPanel;
        private CollapsibleSection maskSection;

        private Label maskHint;

        private Button colourTrackButton;

        private Button mergeButton;
        private Label mergeLabel;

        private Label effectOwnerLabel;

        private string lastProjectFolder;

        private CheckBox areaCheck;
        private TableLayoutPanel areaPanel;
        private NumericUpDown areaX, areaY, areaW, areaH, areaAngle;
        private Button areaDrawButton, areaResetButton;
        private bool drawAreaMode, areaDragging, updatingArea;
        private bool areaEditMode, areaMoving;
        private int activeAreaHandle = -1;
        private TrackerRegion areaOriginal, areaRegionRef;
        private Button areaEditButton;

        private EffectOptionsPanel effectOptions;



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
            fileMenu.DropDownItems.Add(MakeMenuItem("Export video...", Keys.Control | Keys.E,
                (s, e) => ExportVideo()));
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add(MakeMenuItem("Exit", Keys.None, (s, e) => Close()));

            menu.Items.Add(fileMenu);

            var editMenu = new ToolStripMenuItem("Edit");
            undoItem = new ToolStripMenuItem("Undo") { ShortcutKeyDisplayString = "Ctrl+Z", Enabled = false };
            redoItem = new ToolStripMenuItem("Redo") { ShortcutKeyDisplayString = "Ctrl+Y", Enabled = false };
            undoItem.Click += (s, e) => UndoAction();
            redoItem.Click += (s, e) => RedoAction();
            editMenu.DropDownItems.Add(undoItem);
            editMenu.DropDownItems.Add(redoItem);
            menu.Items.Add(editMenu);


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
                Text = "Regions",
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
                Text = "Delete region",
                Size = new System.Drawing.Size(110, 28),
                Location = new System.Drawing.Point(10, 300),
                Enabled = false
            };

            removeKeyframeButton = new Button
            {
                Text = "Remove keyframe",
                Size = new System.Drawing.Size(125, 28),
                Location = new System.Drawing.Point(125, 300),
                Enabled = false
            };
            removeKeyframeButton.Click += (s, e) => RemoveKeyframeAtCurrentFrame();
            propertiesPanel.Controls.Add(removeKeyframeButton);

            trackerList.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                e.DrawBackground();
                var t = (Tracker)trackerList.Items[e.Index];

                using (var swatch = new SolidBrush(t.Color))
                    e.Graphics.FillRectangle(swatch, e.Bounds.X + 3, e.Bounds.Y + 4, 10, e.Bounds.Height - 8);

                using (var text = new SolidBrush(t.Enabled ? e.ForeColor : Color.Gray))
                    e.Graphics.DrawString(t.Name + (t.Kind == RegionKind.Fixed ? "  [fixed]" : ""), e.Font, text, e.Bounds.X + 18, e.Bounds.Y + 2);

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
                ScheduleCommit("Rename region");
            };

            enabledCheck.CheckedChanged += (s, e) =>
            {
                timeline.Invalidate();
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.Enabled = enabledCheck.Checked;
                RefreshEffectPreview();
                trackerList.Invalidate();
                videoPreview.Invalidate();
                CommitUndo("Enable/disable region");
            };

            kindCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(110, 217),
                Width = 140,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.White,
                Enabled = false
            };
            kindCombo.Items.AddRange(new object[] { "Tracked", "Fixed" });
            kindCombo.SelectedIndex = 0;

            kindCombo.SelectedIndexChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null || isTracking) return;

                selectedTracker.Kind = (RegionKind)kindCombo.SelectedIndex;
                UpdatePropertiesPanel();
                RefreshEffectPreview();
                trackerList.Invalidate();
                timeline.Invalidate();
                videoPreview.Invalidate();
                CommitUndo("Change region type");
            };

            propertiesPanel.Controls.Add(kindCombo);

            rotateCheck.CheckedChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.TrackRotation = rotateCheck.Checked;
                CommitUndo("Change rotation tracking");
            };

            scaleCheck.CheckedChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null) return;
                selectedTracker.TrackScale = scaleCheck.Checked;
                CommitUndo("Change scale tracking");
            };

            deleteTrackerButton.Click += (s, e) =>
            {
                if (selectedTracker == null || isTracking) return;
                trackers.Remove(selectedTracker);
                SelectTracker(null);
                RefreshTrackerList();
                RefreshEffectPreview();
                CommitUndo("Delete region");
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
            effectCombo.Items.AddRange(new object[]
    { "Text", "Colour shift (hue, saturation)", "Glitch", "Static noise" });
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

                Tracker owner = EffectOwner;
                int idx = effectCombo.SelectedIndex;

                if (idx <= 0)
                    owner.Effects.Clear();
                else
                {
                    var type = (EffectType)(idx - 1);
                    if (owner.Effects.Count == 0)
                        owner.Effects.Add(new EffectLayer());

                    EffectLayer fx = owner.Effects[0];
                    fx.Type = type;
                    fx.Amount = EffectLayer.DefaultAmount(type);
                }

                isUpdatingUi = true;
                UpdateEffectPanel();
                isUpdatingUi = false;
                UpdateEffectOwnerLabel();
                RefreshEffectPreview();
                CommitUndo("Change effect");
            };

            amountSlider.Scroll += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                if (isUpdatingUi || fx == null) return;
                fx.Amount = amountSlider.Value;
                UpdateEffectLabels(fx);
                RefreshEffectPreview();
                ScheduleCommit("Change effect amount");
            };

            opacitySlider.Scroll += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                if (isUpdatingUi || fx == null) return;
                fx.Opacity = opacitySlider.Value;
                UpdateEffectLabels(fx);
                RefreshEffectPreview();
                ScheduleCommit("Change effect opacity");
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
                CommitUndo("Change effect colour");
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

            maskPanel = new ColourMaskPanel { Visible = false };

            maskPanel.Edited += (label, continuous) =>
            {
                if (MaskEffect == null || !MaskEffect.UseColourMask)
                    SetPickMode(false);

                RefreshEffectPreview();

                if (continuous) ScheduleCommit(label);
                else CommitUndo(label);
            };

            maskPanel.PickRequested += () => SetPickMode(!pickingColour);

           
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

            timeline.SplitRequested += t => SplitBlockAtPlayhead(t);
            timeline.DeleteBlockRequested += (t, sec) => DeleteBlock(t, sec);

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

            jumpStartButton = new Button
            {
                Text = "<<",
                Size = new System.Drawing.Size(45, 32),
                Location = new System.Drawing.Point(190, 10)
            };
            jumpEndButton = new Button
            {
                Text = ">>",
                Size = new System.Drawing.Size(45, 32),
                Location = new System.Drawing.Point(238, 10)
            };
            trackBackOneButton = new Button
            {
                Text = "Track <1",
                Size = new System.Drawing.Size(62, 30),
                Location = new System.Drawing.Point(155, 92)
            };
            trackForwardOneButton = new Button
            {
                Text = "Track 1>",
                Size = new System.Drawing.Size(62, 30),
                Location = new System.Drawing.Point(220, 92)
            };

            var tips = new ToolTip();
            tips.SetToolTip(jumpStartButton, "Jump to the start of the tracked section");
            tips.SetToolTip(jumpEndButton, "Jump to the end of the tracked section");
            tips.SetToolTip(trackBackOneButton, "Track back one frame");
            tips.SetToolTip(trackForwardOneButton, "Track forward one frame");

            jumpStartButton.Click += (s, e) => JumpToTrackedEdge(false);
            jumpEndButton.Click += (s, e) => JumpToTrackedEdge(true);
            trackBackOneButton.Click += (s, e) => StartTracking(-1, true);
            trackForwardOneButton.Click += (s, e) => StartTracking(1, true);

            playbackPanel.Controls.Add(jumpStartButton);
            playbackPanel.Controls.Add(jumpEndButton);
            playbackPanel.Controls.Add(trackBackOneButton);
            playbackPanel.Controls.Add(trackForwardOneButton);

            var sensitivityLabel = new Label
            {
                Text = "Sensitivity",
                AutoSize = true,
                Location = new System.Drawing.Point(10, 192),
                ForeColor = Color.White
            };

            trackPresetCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(80, 188),
                Width = 100,
                Enabled = false
            };
            trackPresetCombo.Items.AddRange(new object[] { "Strict", "Normal", "Tolerant", "Custom" });
            trackPresetCombo.SelectedIndex = 1;

            trackAdvancedButton = new Button
            {
                Text = "Advanced...",
                Location = new System.Drawing.Point(188, 186),
                Size = new System.Drawing.Size(90, 26),
                Enabled = false
            };

            trackPresetCombo.SelectedIndexChanged += (s, e) =>
            {
                if (isUpdatingUi || selectedTracker == null || isTracking) return;

                int idx = trackPresetCombo.SelectedIndex;

                if (idx >= 0 && idx <= 2)
                {
                    // Loading a preset must not switch the resume settings off
                    TrackingSettings previous = selectedTracker.Tracking;
                    TrackingSettings fresh = TrackingSettings.FromPreset((TrackingPreset)idx);

                    fresh.ResumeSearch = previous.ResumeSearch;
                    fresh.ResumeMaxFrames = previous.ResumeMaxFrames;
                    fresh.ResumeMatchPercent = previous.ResumeMatchPercent;
                    fresh.ResumeHoldGap = previous.ResumeHoldGap;
                    fresh.ResumeKeepExisting = previous.ResumeKeepExisting;

                    selectedTracker.Tracking = fresh;
                }
                else if (selectedTracker.Tracking.Preset != TrackingPreset.Custom)
                {
                    OpenTrackingAdvanced();      // picking "Custom" means "let me edit the values"
                    return;
                }

                isUpdatingUi = true;
                UpdateTrackingPanel();
                isUpdatingUi = false;
                CommitUndo("Change sensitivity");
            };

            trackAdvancedButton.Click += (s, e) => OpenTrackingAdvanced();

            playbackPanel.Controls.Add(sensitivityLabel);
            playbackPanel.Controls.Add(trackPresetCombo);
            playbackPanel.Controls.Add(trackAdvancedButton);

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

            commitTimer = new System.Windows.Forms.Timer { Interval = 700 };
            commitTimer.Tick += (s, e) => CommitUndo(pendingLabel ?? "Edit");

            timeline.EditCompleted += label => CommitUndo(label);
            ArrangeInterface(mainLayout, propertiesPanel, timelinePanel, playbackPanel,
    previousButton, nextButton);
        }

        private void ArrangeInterface(
    TableLayoutPanel mainLayout, Panel propertiesPanel, Panel timelinePanel,
    Panel playbackPanel, Button previousButton, Button nextButton)
        {
            mainLayout.SuspendLayout();

            var tips = new ToolTip();
            Color panelBack = Color.FromArgb(45, 45, 45);
            Color captionColour = Color.FromArgb(170, 170, 170);

            // ---------- right column: collapsible sections ----------
            var regionsSection = new CollapsibleSection("Regions");
            var settingsSection = new CollapsibleSection("Region settings");
            var effectSection = new CollapsibleSection("Effect");
            maskSection = new CollapsibleSection("Colour mask");

            trackerList.Height = 130;
            regionsSection.AddItem(trackerList);
            deleteTrackerButton.Text = "Delete region";
            regionsSection.AddItem(deleteTrackerButton, false);

            regionsSection.AddCaption("Show effects in preview");
            regionsSection.AddItem(showEffectsCombo);

            settingsSection.AddCaption("Name");
            settingsSection.AddItem(nameBox);

            settingsSection.AddCaption("Type");
            isUpdatingUi = true;
            kindCombo.Items.Clear();
            kindCombo.Items.AddRange(new object[]
                { "Tracked - follows the object", "Fixed - stays where it is placed" });
            kindCombo.SelectedIndex = 0;
            isUpdatingUi = false;
            settingsSection.AddItem(kindCombo);

            enabledCheck.Text = "Enabled";
            rotateCheck.Text = "Follow rotation";
            scaleCheck.Text = "Follow size changes";
            settingsSection.AddItem(enabledCheck, false);
            settingsSection.AddItem(rotateCheck, false);
            settingsSection.AddItem(scaleCheck, false);
            settingsSection.AddItem(removeKeyframeButton, false);

            mergeButton = new Button
            {
                Text = "Merge with other regions...",
                AutoSize = true,
                Enabled = false
            };
            mergeButton.Click += (s, e) => OpenMergeDialog();

            mergeLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new System.Drawing.Size(280, 0),
                ForeColor = Color.FromArgb(170, 170, 170)
            };

            settingsSection.AddItem(mergeButton, false);
            settingsSection.AddItem(mergeLabel, false);

            amountSlider.AutoSize = false; amountSlider.Height = 30;
            opacitySlider.AutoSize = false; opacitySlider.Height = 30;
            colourButton.Text = "Choose colour...";

            effectSection.AddCaption("Effect type");
            effectOwnerLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new System.Drawing.Size(280, 0),
                ForeColor = Color.Orange,
                Visible = false
            };
            effectSection.AddItem(effectOwnerLabel, false);
            effectSection.AddItem(effectCombo);
            effectSection.AddItem(amountLabel, false);
            effectSection.AddItem(amountSlider);
            effectSection.AddItem(colourButton, false);
            effectSection.AddItem(opacityLabel, false);
            effectSection.AddItem(opacitySlider);

            effectOptions = new EffectOptionsPanel { Visible = false };
            effectOptions.Edited += (label, continuous) =>
            {
                RefreshEffectPreview();

                if (continuous) ScheduleCommit(label);
                else CommitUndo(label);
            };
            effectSection.AddItem(effectOptions);

            areaCheck = new CheckBox
            {
                Text = "Use a different area than the region",
                AutoSize = true,
                ForeColor = Color.White,
                Visible = false
            };

            areaCheck.CheckedChanged += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                if (updatingArea || fx == null) return;

                if (areaCheck.Checked)
                {
                    TrackerRegion? reg = selectedTracker != null ? ReferenceRegionFor(selectedTracker) : null;

                    if (!reg.HasValue)
                    {
                        updatingArea = true;
                        areaCheck.Checked = false;
                        updatingArea = false;
                        trackStatusLabel.Text = "This region has no position yet to base the area on";
                        return;
                    }

                    if (fx.AreaWidth <= 0 || fx.AreaHeight <= 0 || fx.AreaRefWidth <= 0)
                        ResetAreaToRegion(fx, reg.Value);

                    fx.UseArea = true;
                    SetAreaEdit(true);
                }
                else
                {
                    fx.UseArea = false;
                    SetAreaMode(false); 
                    SetAreaEdit(false);
                }

                UpdateAreaPanel();
                RefreshEffectPreview();
                videoPreview.Invalidate();
                CommitUndo("Change effect area");
            };

            areaPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Margin = new Padding(0),
                Visible = false
            };
            areaPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            areaPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Func<string, decimal, decimal, Action<EffectLayer, double>, NumericUpDown> addField =
                (caption, min, max, apply) =>
                {
                    var label = new Label
                    {
                        Text = caption,
                        AutoSize = true,
                        ForeColor = Color.White,
                        Anchor = AnchorStyles.Left,
                        Margin = new Padding(3, 6, 8, 3)
                    };

                    var box = new NumericUpDown
                    {
                        Minimum = min,
                        Maximum = max,
                        DecimalPlaces = 0,
                        Width = 80,
                        Anchor = AnchorStyles.Left,
                        Margin = new Padding(3)
                    };

                    box.ValueChanged += (s, e) =>
                    {
                        if (updatingArea) return;

                        EffectLayer fx = CurrentEffect;
                        TrackerRegion? reg = selectedTracker != null
                ? selectedTracker.GetDisplayRegionAt(currentFrameIndex) : null;

                        if (fx == null || !fx.UseArea || !reg.HasValue) return;

                        fx.RebaseTo(reg.Value.Width, reg.Value.Height);   // so the other values stay exact
                        apply(fx, (double)box.Value);

                        RefreshEffectPreview();
                        videoPreview.Invalidate();
                        ScheduleCommit("Change effect area");
                    };

                    areaPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    areaPanel.RowCount = areaPanel.RowStyles.Count;
                    areaPanel.Controls.Add(label, 0, areaPanel.RowCount - 1);
                    areaPanel.Controls.Add(box, 1, areaPanel.RowCount - 1);
                    return box;
                };

            areaX = addField("Position across (px)", -5000, 5000, (f, v) => f.AreaOffsetX = v);
            areaY = addField("Position down (px)", -5000, 5000, (f, v) => f.AreaOffsetY = v);
            areaW = addField("Width (px)", 1, 5000, (f, v) => f.AreaWidth = v);
            areaH = addField("Height (px)", 1, 5000, (f, v) => f.AreaHeight = v);
            areaAngle = addField("Angle (\u00B0)", -180, 180, (f, v) => f.AreaAngle = v);

            areaDrawButton = new Button { Text = "Draw area on video", AutoSize = true };
            areaResetButton = new Button { Text = "Whole region", AutoSize = true };

            areaEditButton = new Button { Text = "Edit area on video", AutoSize = true };
            areaEditButton.Click += (s, e) =>
            {
                if (areaEditMode) { SetAreaEdit(false); return; }

                if (pickingColour) SetPickMode(false);
                SetAreaEdit(true);
            };

            areaDrawButton.Click += (s, e) =>
            {
                if (drawAreaMode) { SetAreaMode(false); return; }

                if (selectedTracker == null || !selectedTracker.GetDisplayRegionAt(currentFrameIndex).HasValue)
                {
                    trackStatusLabel.Text = "Go to a frame where the region is visible first";
                    return;
                }

                if (pickingColour) SetPickMode(false);
                SetAreaMode(true);
            };

            areaResetButton.Click += (s, e) =>
            {
                EffectLayer fx = CurrentEffect;
                TrackerRegion? reg = selectedTracker != null
                    ? selectedTracker.GetDisplayRegionAt(currentFrameIndex) : null;

                if (fx == null || !reg.HasValue) return;

                ResetAreaToRegion(fx, reg.Value);
                UpdateAreaPanel();
                RefreshEffectPreview();
                videoPreview.Invalidate();
                CommitUndo("Reset effect area");
            };

            var areaButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = true,
                Margin = new Padding(0, 4, 0, 0),
                MaximumSize = new System.Drawing.Size(290, 0)
            };
            areaButtons.Controls.Add(areaEditButton);
            areaButtons.Controls.Add(areaDrawButton);
            areaButtons.Controls.Add(areaResetButton);

            areaPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            areaPanel.RowCount = areaPanel.RowStyles.Count;
            areaPanel.Controls.Add(areaButtons, 0, areaPanel.RowCount - 1);
            areaPanel.SetColumnSpan(areaButtons, 2);

            effectSection.AddItem(areaCheck, false);
            effectSection.AddItem(areaPanel);

            maskHint = new Label
            {
                Text = "Choose an effect first. The colour mask limits where that effect applies.",
                AutoSize = true,
                MaximumSize = new System.Drawing.Size(280, 0),
                ForeColor = Color.FromArgb(170, 170, 170),
                Visible = false
            };
            maskSection.AddItem(maskHint, false);
            maskSection.AddItem(maskPanel);
            maskSection.Visible = false;

            var stack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                BackColor = panelBack
            };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            foreach (CollapsibleSection s in new[] { regionsSection, settingsSection, effectSection, maskSection })
            {
                s.Dock = DockStyle.Fill;
                stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                stack.Controls.Add(s, 0, stack.RowStyles.Count - 1);
            }
            stack.RowCount = stack.RowStyles.Count;

            var rightScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = panelBack,
                Margin = new Padding(5)
            };
            rightScroll.Controls.Add(stack);

            // ---------- bottom-right: tracking controls ----------
            trackBackButton.Text = "\u25C0 Back"; trackBackButton.Size = new System.Drawing.Size(75, 28);
            trackForwardButton.Text = "Forward \u25B6"; trackForwardButton.Size = new System.Drawing.Size(85, 28);
            stopTrackButton.Text = "Stop"; stopTrackButton.Size = new System.Drawing.Size(50, 28);
            trackBackOneButton.Text = "\u25C0 Back"; trackBackOneButton.Size = new System.Drawing.Size(75, 28);
            trackForwardOneButton.Text = "Forward \u25B6"; trackForwardOneButton.Size = new System.Drawing.Size(85, 28);
            jumpStartButton.Text = "\u25C0 Section edge"; jumpStartButton.Size = new System.Drawing.Size(105, 28);
            jumpEndButton.Text = "Section edge \u25B6"; jumpEndButton.Size = new System.Drawing.Size(105, 28);
            markStopButton.Text = "Mark this frame"; markStopButton.Size = new System.Drawing.Size(130, 28);
            trackPresetCombo.Width = 100;
            trackAdvancedButton.Size = new System.Drawing.Size(90, 28);

            tips.SetToolTip(trackBackButton, "Track backwards from this frame until the target is lost");
            tips.SetToolTip(trackForwardButton, "Track forwards from this frame until the target is lost");
            tips.SetToolTip(stopTrackButton, "Stop tracking (frames tracked so far are kept)");
            tips.SetToolTip(trackBackOneButton, "Track back exactly one frame");
            tips.SetToolTip(trackForwardOneButton, "Track forward exactly one frame");
            tips.SetToolTip(jumpStartButton, "Jump to the previous edge of a tracked section");
            tips.SetToolTip(jumpEndButton, "Jump to the next edge of a tracked section");
            tips.SetToolTip(markStopButton, "Tracking will stop when it reaches this frame");

            trackStatusLabel.AutoSize = false;
            trackStatusLabel.AutoEllipsis = true;
            trackStatusLabel.Size = new System.Drawing.Size(300, 20);
            trackStatusLabel.Margin = new Padding(3, 6, 3, 3);

            var rows = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false
            };

            Action<string, Control[]> addRow = (text, controls) =>
            {
                var f = new FlowLayoutPanel
                {
                    AutoSize = true,
                    WrapContents = false,
                    FlowDirection = FlowDirection.LeftToRight,
                    Margin = new Padding(0)
                };

                f.Controls.Add(new Label
                {
                    Text = text,
                    AutoSize = false,
                    Size = new System.Drawing.Size(78, 28),
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = captionColour,
                    Margin = new Padding(3)
                });

                foreach (Control c in controls)
                {
                    c.Margin = new Padding(2);
                    f.Controls.Add(c);
                }

                rows.Controls.Add(f);
            };

            addRow("Track:", new Control[] { trackBackButton, trackForwardButton, stopTrackButton });
            addRow("One frame:", new Control[] { trackBackOneButton, trackForwardOneButton });
            addRow("Jump to:", new Control[] { jumpStartButton, jumpEndButton });
            addRow("Stop at:", new Control[] { markStopButton });
            addRow("Sensitivity:", new Control[] { trackPresetCombo, trackAdvancedButton });

            colourTrackButton = new Button
            {
                Text = "Colour: off",
                Size = new System.Drawing.Size(150, 28),
                Enabled = false
            };
            colourTrackButton.Click += (s, e) => OpenColourTracking();
            tips.SetToolTip(colourTrackButton,
                "Use the object's colour to help tracking (ignore a moving background, or follow a coloured object)");
            addRow("Colour:", new Control[] { colourTrackButton });
            rows.Controls.Add(trackStatusLabel);

            var trackingPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = panelBack,
                AutoScroll = true,
                Margin = new Padding(5),
                Padding = new Padding(4)
            };
            trackingPanel.Controls.Add(rows);

            // ---------- transport bar above the timeline ----------
            previousButton.Text = "\u25C0 Frame"; previousButton.Size = new System.Drawing.Size(80, 32);
            playButton.Size = new System.Drawing.Size(70, 32);
            nextButton.Text = "Frame \u25B6"; nextButton.Size = new System.Drawing.Size(80, 32);
            tips.SetToolTip(previousButton, "Previous frame");
            tips.SetToolTip(playButton, "Play / pause");
            tips.SetToolTip(nextButton, "Next frame");

            timeLabel.Dock = DockStyle.None;
            timeLabel.AutoSize = true;
            timeLabel.Padding = Padding.Empty;
            timeLabel.Margin = new Padding(14, 9, 3, 3);
            frameCounter.Margin = new Padding(14, 9, 3, 3);

            var transport = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = panelBack,
                WrapContents = false,
                Margin = new Padding(5, 0, 5, 0),
                Padding = new Padding(4, 4, 4, 0)
            };
            transport.Controls.Add(previousButton);
            transport.Controls.Add(playButton);
            transport.Controls.Add(nextButton);
            transport.Controls.Add(frameCounter);
            transport.Controls.Add(timeLabel);

            // ---------- re-arrange the main grid ----------
            mainLayout.Controls.Remove(propertiesPanel);
            mainLayout.Controls.Remove(playbackPanel);

            mainLayout.ColumnStyles[1].Width = 330;

            mainLayout.RowStyles.Clear();
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 250));
            mainLayout.RowCount = 3;

            mainLayout.SetCellPosition(timelinePanel, new TableLayoutPanelCellPosition(0, 2));
            mainLayout.Controls.Add(transport, 0, 1);
            mainLayout.Controls.Add(rightScroll, 1, 0);
            mainLayout.SetRowSpan(rightScroll, 2);
            mainLayout.Controls.Add(trackingPanel, 1, 2);

            playbackPanel.Dispose();
            propertiesPanel.Dispose();

            mainLayout.ResumeLayout(true);
        }

        private void OpenVideo(object sender, EventArgs e)
        {
            if (isTracking || !ConfirmDiscard())
                return;

            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Filter = "Video Files|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.gif|All Files|*.*";

                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                if (!LoadVideo(dialog.FileName))
                    return;
            }

            ResetProjectState();
            projectPath = null;
            lastSavedSnapshot = Snapshot();
            ResetUndo();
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

            ProjectThumbs.Save(path, currentFrame);
            lastProjectFolder = Path.GetDirectoryName(path);

            projectPath = path;
            lastSavedSnapshot = Snapshot();
            UpdateTitle();
            return true;
        }

        private void OpenProject()
        {
            if (isTracking || !ConfirmDiscard())
                return;

            string path = PickProjectFile();
            if (path == null)
                return;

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
                    dlg.Filter = "Video Files|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.gif|All Files|*.*";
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

            if (pickingColour)
            {
                if (e.Button == MouseButtons.Left)
                    PickColourAt(e.Location);
                else
                    SetPickMode(false);
                return;
            }

            if (drawAreaMode)
            {
                if (e.Button == MouseButtons.Left && GetVideoDisplayRect().Contains(e.Location))
                {
                    areaDragging = true;
                    drawStart = e.Location;
                    drawRectangle = Rectangle.Empty;
                }
                else
                    SetAreaMode(false);

                return;
            }

            if (areaEditMode)
            {
                EffectLayer afx = CurrentEffect;
                TrackerRegion? areg = selectedTracker != null
                    ? selectedTracker.GetDisplayRegionAt(currentFrameIndex) : null;

                if (afx == null || !afx.UseArea)
                {
                    SetAreaEdit(false);
                    return;
                }

                if (e.Button != MouseButtons.Left || !areg.HasValue)
                    return;                       // nothing visible to edit on this frame

                TrackerRegion world = EffectRenderer.AreaFor(areg.Value, afx);
                PointF[] ahp = GetHandlePoints(world);

                for (int i = ahp.Length - 1; i >= 0; i--)
                {
                    if (HandleRect(ahp[i]).Contains(e.Location))
                    {
                        activeAreaHandle = i;
                        areaOriginal = world;
                        areaRegionRef = areg.Value;
                        moveStart = ControlToVideo(e.Location);
                        return;
                    }
                }

                if (world.Contains(ControlToVideo(e.Location)))
                {
                    areaMoving = true;
                    areaOriginal = world;
                    areaRegionRef = areg.Value;
                    moveStart = ControlToVideo(e.Location);
                }

                return;      // clicks elsewhere do nothing, so no region is created by accident
            }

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

            if (areaEditMode && (activeAreaHandle >= 0 || areaMoving))
            {
                EffectLayer afx = CurrentEffect;
                if (afx == null) return;

                PointF p = ClampToVideo(ControlToVideo(e.Location));
                TrackerRegion edited;

                if (areaMoving)
                {
                    edited = areaOriginal;
                    edited.CenterX = Math.Clamp(areaOriginal.CenterX + (p.X - moveStart.X),
                        0, currentFrame.Width);
                    edited.CenterY = Math.Clamp(areaOriginal.CenterY + (p.Y - moveStart.Y),
                        0, currentFrame.Height);
                }
                else if (activeAreaHandle == 4)
                {
                    float angle = (float)(Math.Atan2(
                        p.Y - areaOriginal.CenterY,
                        p.X - areaOriginal.CenterX) * 180.0 / Math.PI) + 90f;

                    if ((ModifierKeys & Keys.Shift) != 0)
                        angle = (float)(Math.Round(angle / 15.0) * 15.0);

                    edited = areaOriginal;
                    edited.Rotation = angle;
                }
                else
                {
                    edited = ResizeRegion(areaOriginal, p, activeAreaHandle);
                }

                ApplyAreaWorld(afx, areaRegionRef, edited);
                UpdateAreaPanel();
                RefreshEffectPreview();
                videoPreview.Invalidate();
                return;
            }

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

            if (!isDrawingTracker && !areaDragging) return;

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
            if (areaDragging)
            {
                FinishAreaDraw();
                return;
            }
            if (activeAreaHandle >= 0 || areaMoving)
            {
                activeAreaHandle = -1;
                areaMoving = false;
                CommitUndo("Edit effect area");
                return;
            }
            string label = null;

            if (activeResizeHandle == 4) label = "Rotate region";
            else if (activeResizeHandle >= 0) label = "Resize region";
            else if (isMovingTracker) label = "Move region";
            else if (isDrawingTracker) label = redefiningSelected ? "Add region block" : "New region";

            VideoPreview_MouseUpCore(sender, e);

            if (label != null)
                CommitUndo(label);
        }

        private void VideoPreview_MouseUpCore(object sender, MouseEventArgs e)
        {
            UpdateRemoveKeyframeButton();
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
                UpdateRemoveKeyframeButton();
                RefreshEffectPreview();
                videoPreview.Invalidate();
                return;
            }

            int id = nextTrackerId++;

            Tracker tracker = new Tracker
            {
                Id = id,
                Name = "Tracker " + id,
                Color = GetTrackerColor(id)
            };

            tracker.SetKeyframe(currentFrameIndex, drawn, KeyframeSource.Manual);
            tracker.AddSectionAt(currentFrameIndex, totalVideoFrames - 1);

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

                if (tracker == selectedTracker && !isTracking)
                {
                    EffectLayer areaFx = CurrentEffect;

                    if (areaFx != null && areaFx.UseArea)
                    {
                        TrackerRegion areaRegion = EffectRenderer.AreaFor(region.Value, areaFx);

                        using (var areaPen = new Pen(Color.Orange, 2))
                        {
                            areaPen.DashStyle = System.Drawing.Drawing2D.DashStyle.DashDot;
                            e.Graphics.DrawPolygon(areaPen,
                                Array.ConvertAll(areaRegion.GetCorners(), VideoToControl));
                        }
                        if (areaEditMode)
                        {
                            PointF[] ah = GetHandlePoints(areaRegion);

                            PointF topMid = new PointF((ah[0].X + ah[1].X) / 2f, (ah[0].Y + ah[1].Y) / 2f);
                            using (var line = new Pen(Color.Orange, 1))
                                e.Graphics.DrawLine(line, topMid, ah[4]);

                            for (int i = 0; i < 4; i++)
                            {
                                Rectangle h = HandleRect(ah[i]);
                                e.Graphics.FillRectangle(Brushes.Orange, h);
                                e.Graphics.DrawRectangle(Pens.Black, h);
                            }

                            Rectangle rh = HandleRect(ah[4]);
                            e.Graphics.FillEllipse(Brushes.Orange, rh);
                            e.Graphics.DrawEllipse(Pens.Black, rh);
                        }
                    }
                }

                using (var font = new Font("Segoe UI", 8.5f,
    tracker == selectedTracker ? FontStyle.Bold : FontStyle.Regular))
                using (var brush = new SolidBrush(tracker.Color))
                {
                    e.Graphics.DrawString(tracker.Name, font, Brushes.Black, corners[0].X + 1, corners[0].Y - 15);
                    e.Graphics.DrawString(tracker.Name, font, brush, corners[0].X, corners[0].Y - 16);
                }

                if (tracker == selectedTracker && !isTracking && !areaEditMode)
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

            if ((isDrawingTracker || areaDragging) && !drawRectangle.IsEmpty)
            {
                // Tracker colour = adding to that tracker; white = new tracker; orange = effect area
                Color drawColor = areaDragging ? Color.Orange
                    : redefiningSelected && selectedTracker != null ? selectedTracker.Color : Color.White;

                using (Pen pen = new Pen(drawColor, 2))
                    e.Graphics.DrawRectangle(pen, drawRectangle);
            }

            // Status hint: what will a drag do right now?
            if (!isTracking && !isDrawingTracker && !isMovingTracker && activeResizeHandle < 0)
            {
                string hint;

                //string kindWord = drawKind == RegionKind.Fixed ? "fixed" : "tracked";

                if (pickingColour)
                    hint = "Click on the video to pick a colour   (Esc to cancel)";
                else if (drawAreaMode)
                    hint = "Drag on the video to draw the effect area   (Esc to cancel)";
                else if (areaEditMode)
                    hint = "Editing the effect area: drag to move, corners to resize, circle to rotate   (Esc to finish)";
                else if (selectedTracker == null)
                    hint = "Drag on the video to create a new region";
                else if (selectedTracker.Enabled &&
                         !selectedTracker.GetDisplayRegionAt(currentFrameIndex).HasValue)
                    hint = "Drag to add a block to \"" + selectedTracker.Name +
                           "\" on this frame   (Shift = new region)";
                else
                    hint = "Editing \"" + selectedTracker.Name +
                           "\"   -   drag empty space to create a new region";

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
        private async void StartTracking(int direction, bool singleFrame = false)
        {
            if (isTracking || selectedTracker == null || currentVideo == null)
                return;

            if (selectedTracker.Kind == RegionKind.Fixed)
            {
                trackStatusLabel.Text = "Fixed regions aren't tracked";
                return;
            }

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

            if (singleFrame)
                stop = startFrame + direction;

            // Snapshot manual keyframes so the background thread never touches the tracker
            var keyframes = new HashSet<long>(
                tracker.Frames
                    .Where(kv => kv.Value.Source == KeyframeSource.Manual && !kv.Value.Lost)
                    .Select(kv => kv.Key));

            // Snapshot of frames that already hold real data, for "don't overwrite" resume searching
            Dictionary<long, TrackerRegion> existingFrames = tracker.Frames
                .Where(kv => !kv.Value.Lost)
                .ToDictionary(kv => kv.Key, kv => kv.Value.Region);

            bool trackRot = tracker.TrackRotation;
            bool trackScl = tracker.TrackScale;

            TrackingSettings trackSettings = tracker.Tracking.Clone();   // the background thread gets its own copy
            trackSettings.Sanitise();

            ColourTrackingSettings colourSettings = tracker.ColourTrack.Clone();
            colourSettings.Sanitise();

            trackingCts = new CancellationTokenSource();
            CancellationToken token = trackingCts.Token;
            SetTrackingUi(true);

            var progress = new Progress<TrackProgress>(p =>
            {
                if (!p.Searching)
                {
                    if (p.Lost)
                        tracker.MarkLostRange(p.Frame, p.Frame, p.Region);
                    else
                        tracker.SetKeyframe(p.Frame, p.Region, KeyframeSource.Tracked);

                    tracker.ExtendSectionFrom(startFrame, p.Frame);
                }

                // Only some reports carry a preview image, which keeps the UI responsive
                if (p.PreviewJpeg != null)
                {
                    SetTrackPreview(p.PreviewJpeg, p.Frame);
                    trackStatusLabel.Text = (p.Searching ? "Searching for the target... frame "
                                                         : "Tracking... frame ") + p.Frame;
                    timeline.CurrentFrame = p.Frame;
                    videoPreview.Invalidate();
                }
            });

            TrackResult result;

            try
            {
                result = await Task.Run(() => RegionTracker.Run(
      path, start.Value, startFrame, direction, stop,
      keyframes, trackRot, trackScl, trackSettings, singleFrame, colourSettings, existingFrames, total, token, progress));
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
                ApplyLost(tracker, startFrame, result.EventFrame, direction,
     tracker.GetRegionAt(result.LastGoodFrame) ?? start.Value);

            if (!singleFrame)
                trackStopFrame = null;      // a single step shouldn't use up your stop marker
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
                    trackStatusLabel.Text = !singleFrame ? "Reached stop frame"
                        : result.LastGoodFrame == startFrame
                            ? "Couldn't follow the target to the next frame"
                            : "Tracked 1 frame";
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
            CommitUndo(singleFrame ? "Track one frame" : direction > 0 ? "Track forward" : "Track backward");
        }

        private void ApplyLost(Tracker tracker, long fromFrame, long lostFrame,
    int direction, TrackerRegion held)
        {
            // The block must include the lost frame so its dashed box can be drawn
            tracker.ExtendSectionFrom(fromFrame, lostFrame);

            long first = lostFrame;

            if (direction < 0)
            {
                // Backwards: the lost span starts just after the nearest earlier data in this block
                TrackerSection sec = tracker.SectionAt(lostFrame);
                long floor = sec != null ? sec.Start : 0;

                while (first - 1 >= floor && !tracker.Frames.ContainsKey(first - 1))
                    first--;
            }

            tracker.MarkLostRange(first, first, held);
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
            trackBackOneButton.Enabled = !busy;
            trackForwardOneButton.Enabled = !busy;
            jumpStartButton.Enabled = !busy;
            jumpEndButton.Enabled = !busy;

            UpdatePropertiesPanel();
            UpdateUndoMenu();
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
            if (drawAreaMode) SetAreaMode(false); if (areaEditMode) SetAreaEdit(false);
            if (pickingColour) SetPickMode(false);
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
     scaleCheck.Enabled = deleteTrackerButton.Enabled =
    nameBox.Enabled = enabledCheck.Enabled = rotateCheck.Enabled =
    scaleCheck.Enabled = deleteTrackerButton.Enabled = has && !isTracking;

            bool tracked = has && selectedTracker.Kind == RegionKind.Tracked;
            rotateCheck.Enabled = scaleCheck.Enabled = tracked && !isTracking;
            kindCombo.Enabled = has && !isTracking;
            kindCombo.SelectedIndex = has ? (int)selectedTracker.Kind : 0;

            nameBox.Text = has ? selectedTracker.Name : "";
            enabledCheck.Checked = has && selectedTracker.Enabled;
            rotateCheck.Checked = has && selectedTracker.TrackRotation;
            scaleCheck.Checked = has && selectedTracker.TrackScale;

            UpdateEffectPanel();
            UpdateTrackingPanel();
            UpdateMergePanel();
            UpdateEffectOwnerLabel();
            UpdateRemoveKeyframeButton();
            isUpdatingUi = false;
        }

        // Manual region on a frame. Outside every block, this starts a new block.
        private void ApplyManualRegion(Tracker t, long frame, TrackerRegion region)
        {
            if (!t.InAnySection(frame))
                t.AddSectionAt(frame, totalVideoFrames - 1);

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

            // Pressing Play on the last frame starts again from the beginning
            if (play && currentFrameIndex >= totalVideoFrames - 1)
                SeekToFrame(0);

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
            UpdateRemoveKeyframeButton();
            if (areaPanel != null && areaPanel.Visible)
                UpdateAreaPanel();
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
                if (!pickingColour && showEffectsCombo.SelectedIndex != 2 &&
     trackers.Any(t => t.Enabled && t.Effects.Count > 0))
                {
                    composed = currentFrame.Clone();

                    lastRenderHadEffects = EffectRenderer.ApplyTrackers(
                        composed, trackers, currentFrameIndex,
                        t => showEffectsCombo.SelectedIndex == 1 || t == selectedTracker);

                    if (!lastRenderHadEffects)
                    {
                        composed.Dispose();
                        composed = null;
                    }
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

        private void OpenMergeDialog()
        {
            if (selectedTracker == null || isTracking)
                return;

            using (var dlg = new MergeDialog(selectedTracker, trackers))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;

                SetMergeGroup(selectedTracker, dlg.CheckedTrackers);
            }
        }

        private void SetMergeGroup(Tracker self, List<Tracker> chosen)
        {
            int id = self.MergeGroup;
            if (chosen.Count > 0 && id == 0)
                id = trackers.Max(t => t.MergeGroup) + 1;

            // Everyone in this region's current group leaves it, then the chosen ones join
            if (self.MergeGroup != 0)
            {
                int old = self.MergeGroup;
                foreach (Tracker t in trackers.Where(t => t.MergeGroup == old).ToList())
                    t.MergeGroup = 0;
            }

            if (chosen.Count > 0)
            {
                self.MergeGroup = id;
                foreach (Tracker t in chosen)
                    t.MergeGroup = id;
            }

            // A group of one is not a group
            var lonely = trackers.Where(t => t.MergeGroup != 0)
                .GroupBy(t => t.MergeGroup)
                .Where(g => g.Count() == 1)
                .Select(g => g.First())
                .ToList();
            foreach (Tracker t in lonely)
                t.MergeGroup = 0;

            RefreshEffectPreview();
            UpdatePropertiesPanel();
            timeline.Invalidate();
            videoPreview.Invalidate();
            CommitUndo("Change merged regions");
        }

        private void UpdateMergePanel()
        {
            if (mergeButton == null) return;

            bool has = selectedTracker != null;
            mergeButton.Enabled = has && !isTracking && trackers.Count > 1;

            if (!has)
            {
                mergeLabel.Text = "";
                return;
            }

            var others = selectedTracker.MergeGroup == 0
                ? new List<Tracker>()
                : trackers.Where(t => t.MergeGroup == selectedTracker.MergeGroup &&
                                      t != selectedTracker).ToList();

            if (others.Count == 0)
            {
                mergeLabel.Text = "Not merged. Each region applies its own effect.";
                return;
            }

            Tracker lead = trackers.FirstOrDefault(
                t => t.MergeGroup == selectedTracker.MergeGroup && t.Enabled && t.Effects.Count > 0);

            mergeLabel.Text = "Merged with: " + string.Join(", ", others.Select(t => t.Name)) + ". " +
                (lead != null ? "The group uses the effect of \"" + lead.Name + "\"."
                              : "None of them has an effect yet.");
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

        // The tracker whose effect is actually applied (the group's lead when merged)
        private Tracker EffectOwner
        {
            get
            {
                if (selectedTracker == null) return null;

                if (selectedTracker.MergeGroup > 0)
                {
                    Tracker lead = trackers.FirstOrDefault(m =>
                        m.MergeGroup == selectedTracker.MergeGroup && m.Enabled && m.Effects.Count > 0);
                    if (lead != null) return lead;
                }

                return selectedTracker;
            }
        }

        private EffectLayer CurrentEffect
        {
            get
            {
                Tracker o = EffectOwner;
                return o != null && o.Effects.Count > 0 ? o.Effects[0] : null;
            }
        }

        // The colour mask belongs to the selected region's own effect when it has one,
        // even inside a merge group. Otherwise it falls back to the shared effect.
        private EffectLayer MaskEffect
        {
            get
            {
                if (selectedTracker == null) return null;
                if (selectedTracker.Effects.Count > 0) return selectedTracker.Effects[0];
                return CurrentEffect;
            }
        }

        private void UpdateEffectOwnerLabel()
        {
            if (effectOwnerLabel == null) return;

            Tracker owner = EffectOwner;
            bool shared = selectedTracker != null && owner != null && owner != selectedTracker;

            effectOwnerLabel.Text = shared
     ? "Merged: effect type, size and opacity come from \"" + owner.Name +
       "\". The colour mask below is this region's own."
     : "";
            effectOwnerLabel.Visible = shared;
        }

        private bool ShouldShowEffects(Tracker t)
        {
            if (pickingColour || t == null || !t.Enabled)
                return false;

            // A merged region shows the group's effect even if its own list is empty
            bool hasEffects = t.Effects.Count > 0 ||
                (t.MergeGroup > 0 &&
                 trackers.Any(m => m.MergeGroup == t.MergeGroup && m.Effects.Count > 0));

            if (!hasEffects)
                return false;

            switch (showEffectsCombo.SelectedIndex)
            {
                case 1: return true;                  // all
                case 2: return false;                 // off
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

        // Call with isUpdatingUi already true
        private void UpdateEffectPanel()
        {
            UpdateMaskPanel();
            UpdateAreaPanel();

            EffectLayer fx = CurrentEffect;
            bool on = fx != null;
            bool solid = on && fx.Type == EffectType.SolidColour;
            bool usesAmount = on && UsesAmount(fx.Type);

            effectCombo.Enabled = selectedTracker != null && !isTracking;
            effectCombo.SelectedIndex = on ? (int)fx.Type + 1 : 0;

            amountLabel.Visible = amountSlider.Visible = usesAmount;
            opacityLabel.Visible = opacitySlider.Visible = on;
            colourButton.Visible = solid;

            if (effectOptions != null)
                effectOptions.Bind(fx);

            if (!on) return;

            if (usesAmount)
            {
                AmountRange(fx.Type, out int lo, out int hi);
                amountSlider.Minimum = lo;
                amountSlider.Maximum = hi;
                amountSlider.Value = Math.Max(lo, Math.Min(hi, fx.Amount));
            }

            opacitySlider.Value = Math.Max(0, Math.Min(100, fx.Opacity));
            colourButton.BackColor = Color.FromArgb(fx.ColorArgb);
            UpdateEffectLabels(fx);
        }

        private static bool UsesAmount(EffectType t)
        {
            return t == EffectType.Pixelate || t == EffectType.GaussianBlur ||
                   t == EffectType.BoxBlur || t == EffectType.Glitch || t == EffectType.Noise;
        }

        private static void AmountRange(EffectType t, out int min, out int max)
        {
            switch (t)
            {
                case EffectType.Pixelate: min = 2; max = 100; break;
                case EffectType.Noise: min = 1; max = 20; break;
                default: min = 1; max = 60; break;
            }
        }

        private void UpdateEffectLabels(EffectLayer fx)
        {
            string name;

            switch (fx.Type)
            {
                case EffectType.Pixelate: name = "Block size"; break;
                case EffectType.Glitch: name = "Glitch strength"; break;
                case EffectType.Noise: name = "Grain size"; break;
                default: name = "Blur radius"; break;
            }

            amountLabel.Text = name + ": " + fx.Amount;
            opacityLabel.Text = "Opacity: " + fx.Opacity + "%";
        }





        // Call with isUpdatingUi already true
        private void UpdateMaskPanel()
        {
            EffectLayer fx = MaskEffect;
            maskPanel.Bind(fx);

            if (maskSection != null)
                maskSection.Visible = selectedTracker != null;

            if (maskHint != null)
                maskHint.Visible = selectedTracker != null && fx == null;
        }


        private void SetPickMode(bool on)
        {
            if (pickingColour == on) return;

            pickingColour = on;
            videoPreview.Cursor = on ? Cursors.Cross : Cursors.Default;

            if (maskPanel != null)
                maskPanel.SetPicking(on);

            RefreshEffectPreview();       // effects are hidden while picking, restored afterwards
            videoPreview.Invalidate();
        }

        // Samples the ORIGINAL decoded frame (no effects, no outlines), averaging a 3x3 patch
        private void PickColourAt(System.Drawing.Point location)
        {
            SetPickMode(false);

            if (currentFrame == null || currentFrame.Empty() ||
                !GetVideoDisplayRect().Contains(location))
                return;

            PointF p = ControlToVideo(location);
            int x = Math.Clamp((int)p.X, 0, currentFrame.Width - 1);
            int y = Math.Clamp((int)p.Y, 0, currentFrame.Height - 1);

            int x0 = Math.Max(0, x - 1), y0 = Math.Max(0, y - 1);
            int x1 = Math.Min(currentFrame.Width - 1, x + 1);
            int y1 = Math.Min(currentFrame.Height - 1, y + 1);

            using (var patch = new Mat(currentFrame,
                new OpenCvSharp.Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1)))
            {
                Scalar m = Cv2.Mean(patch);       // BGR order
                maskPanel.AddColour(Color.FromArgb(
                    (int)Math.Round(m.Val2), (int)Math.Round(m.Val1), (int)Math.Round(m.Val0)));
            }
        }

        private ToolStripMenuItem MakeMenuItem(string text, Keys shortcut, EventHandler handler)
        {
            var item = new ToolStripMenuItem(text, null, handler);
            if (shortcut != Keys.None)
                item.ShortcutKeys = shortcut;
            return item;
        }

        private void ExportVideo()
        {
            if (currentVideo == null)
            {
                MessageBox.Show("Open a video first.");
                return;
            }

            if (isTracking)
            {
                MessageBox.Show("Wait for tracking to finish before exporting.");
                return;
            }

            SetPlaying(false);

            // The dialog is modal, so trackers can't be edited while the export thread reads them
            using (var dlg = new ExportDialog(currentVideo.FilePath, trackers, totalVideoFrames))
                dlg.ShowDialog(this);
        }

        private void OpenTrackingAdvanced()
        {
            if (selectedTracker == null || isTracking)
                return;

            using (var dlg = new TrackingSettingsDialog(selectedTracker.Tracking, selectedTracker.Name))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    TrackingSettings result = dlg.Result;
                    result.Sanitise();
                    result.Preset = result.DetectPreset();   // matching a preset shows its name
                    selectedTracker.Tracking = result;
                }
            }

            isUpdatingUi = true;
            UpdateTrackingPanel();
            isUpdatingUi = false;
            CommitUndo("Change tracking settings");
        }

        // Call with isUpdatingUi already true
        private void UpdateTrackingPanel()
        {
            bool has = selectedTracker != null;

            trackPresetCombo.Enabled = trackAdvancedButton.Enabled =
    has && !isTracking && selectedTracker.Kind == RegionKind.Tracked;
            trackPresetCombo.SelectedIndex = has ? (int)selectedTracker.Tracking.Preset : 1;

            if (colourTrackButton != null)
            {
                colourTrackButton.Enabled =
                    has && !isTracking && selectedTracker.Kind == RegionKind.Tracked;

                string mode = "off";
                if (has && selectedTracker.ColourTrack.Mode == ColourTrackMode.FollowColour) mode = "follow";
                if (has && selectedTracker.ColourTrack.Mode == ColourTrackMode.ColourBlob) mode = "blob";
                colourTrackButton.Text = "Colour: " + mode;
            }
        }

        private void OpenColourTracking()
        {
            if (selectedTracker == null || isTracking ||
                currentFrame == null || currentFrame.Empty())
                return;

            using (Bitmap frameCopy = CurrentFrameAsBitmap())
            using (Mat sourceCopy = currentFrame.Clone())
            using (var dlg = new ColourTrackingDialog(
                selectedTracker.ColourTrack, frameCopy, selectedTracker.Name, sourceCopy))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    ColourTrackingSettings result = dlg.Result;
                    result.Sanitise();
                    selectedTracker.ColourTrack = result;
                    CommitUndo("Change colour tracking");
                }
            }

            isUpdatingUi = true;
            UpdateTrackingPanel();
            isUpdatingUi = false;
        }

        // The decoded frame exactly as in the file: no effects, no outlines
        private Bitmap CurrentFrameAsBitmap()
        {
            int w = currentFrame.Width, h = currentFrame.Height;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);

            BitmapData bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h),
                ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[w * 3];
                long step = currentFrame.Step();

                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(IntPtr.Add(currentFrame.Data, (int)(y * step)), row, 0, row.Length);
                    Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), row.Length);
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }

            return bmp;
        }

        private void JumpToTrackedEdge(bool forward)
        {
            if (isTracking || selectedTracker == null || currentVideo == null)
                return;

            long? target = FindTrackedEdge(selectedTracker, currentFrameIndex, forward);

            if (target.HasValue)
                SeekToFrame(target.Value);
            else
                trackStatusLabel.Text = forward
                    ? "No further tracked section ahead"
                    : "No earlier tracked section";
        }

        // Edges of contiguous runs of real (non-lost) frames
        // Nearest edge (start or end of a run of real frames) in the given direction
        private static long? FindTrackedEdge(Tracker t, long from, bool forward)
        {
            var set = new HashSet<long>(
                t.Frames
                   .Where(kv => !kv.Value.Lost && t.InAnySection(kv.Key))
                    .Select(kv => kv.Key));

            var edges = set
                .Where(f => !set.Contains(f - 1) || !set.Contains(f + 1))
                .OrderBy(f => f)
                .ToList();

            if (forward)
            {
                foreach (long f in edges)
                    if (f > from) return f;
            }
            else
            {
                for (int i = edges.Count - 1; i >= 0; i--)
                    if (edges[i] < from) return edges[i];
            }

            return null;
        }

        private void RemoveKeyframeAtCurrentFrame()
        {
            if (selectedTracker == null || isTracking)
                return;

            Tracker t = selectedTracker;

            if (!t.Frames.TryGetValue(currentFrameIndex, out TrackerFrame fr) ||
                fr.Lost || fr.Source != KeyframeSource.Manual)
            {
                trackStatusLabel.Text = "No keyframe on this frame";
                return;
            }

            TrackerSection sec = t.SectionAt(currentFrameIndex);
            bool hasEarlier = sec != null &&
                t.Frames.Keys.Any(k => k < currentFrameIndex && k >= sec.Start);

            if (!hasEarlier)
            {
                trackStatusLabel.Text = "First keyframe: move the start grip or delete the tracker";
                return;
            }

            t.Frames.Remove(currentFrameIndex);
            trackStatusLabel.Text = "Keyframe removed";

            RefreshEffectPreview();
            timeline.Invalidate();
            videoPreview.Invalidate();
            UpdateRemoveKeyframeButton();
            CommitUndo("Remove keyframe");
        }

        private bool CanRemoveKeyframe(Tracker t, long frame)
        {
            TrackerSection sec = t.SectionAt(frame);

            return sec != null
                && t.Frames.TryGetValue(frame, out TrackerFrame fr)
                && !fr.Lost
                && fr.Source == KeyframeSource.Manual
                && t.Frames.Keys.Any(k => k < frame && k >= sec.Start);
        }

        private void UpdateRemoveKeyframeButton()
        {
            if (removeKeyframeButton == null) return;

            removeKeyframeButton.Enabled = selectedTracker != null && !isTracking &&
                CanRemoveKeyframe(selectedTracker, currentFrameIndex);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Delete && removeKeyframeButton != null &&
                removeKeyframeButton.Enabled &&
                !(ActiveControl is TextBoxBase) && !(ActiveControl is ComboBox))
            {
                RemoveKeyframeAtCurrentFrame();
                return true;
            }

            if (!(ActiveControl is TextBoxBase))
            {
                if (keyData == (Keys.Control | Keys.Z))
                {
                    UndoAction();
                    return true;
                }

                if (keyData == (Keys.Control | Keys.Y) ||
                    keyData == (Keys.Control | Keys.Shift | Keys.Z))
                {
                    RedoAction();
                    return true;
                }
            }

            if (keyData == Keys.Escape && pickingColour)
            {
                SetPickMode(false);
                return true;
            }

            if (keyData == Keys.Escape && drawAreaMode)
            {
                SetAreaMode(false);
                return true;
            }

            if (keyData == Keys.Escape && areaEditMode)
            {
                SetAreaEdit(false);
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void SplitBlockAtPlayhead(Tracker t)
        {
            if (isTracking) return;

            if (!t.SplitSectionAt(currentFrameIndex))
            {
                trackStatusLabel.Text = "Can't split here";
                return;
            }

            AfterBlockEdit();
            CommitUndo("Split block");
        }

        private void DeleteBlock(Tracker t, TrackerSection sec)
        {
            if (isTracking || sec == null) return;

            DialogResult r = MessageBox.Show(
                "Delete this block and its tracking data (frames " + sec.Start + " to " + sec.End + ")?",
                "Delete block", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (r != DialogResult.Yes) return;

            t.DeleteSection(sec);
            AfterBlockEdit();
            CommitUndo("Delete block");
        }

        private void AfterBlockEdit()
        {
            RefreshEffectPreview();
            UpdateRemoveKeyframeButton();
            timeline.Invalidate();
            videoPreview.Invalidate();
        }

        // Only the regions are undoable
        private string CaptureState()
        {
            return ProjectFile.Serialize(new ProjectData { Trackers = trackers });
        }

        private void ResetUndo()
        {
            commitTimer.Stop();
            pendingLabel = null;
            history.Reset(CaptureState());
            UpdateUndoMenu();
        }

        // Call after an edit has finished. Does nothing if the state didn't change.
        private void CommitUndo(string label)
        {
            commitTimer.Stop();
            pendingLabel = null;

            if (currentVideo == null || restoring || isTracking)
                return;

            if (history.Commit(CaptureState(), label))
                UpdateUndoMenu();
        }

        // For continuous edits (sliders, typing): commits once you pause
        private void ScheduleCommit(string label)
        {
            pendingLabel = label;
            commitTimer.Stop();
            commitTimer.Start();
        }

        private void FlushPendingCommit()
        {
            if (commitTimer.Enabled)
                CommitUndo(pendingLabel ?? "Edit");
        }

        private void UpdateUndoMenu()
        {
            if (undoItem == null) return;

            undoItem.Enabled = history.CanUndo && !isTracking;
            redoItem.Enabled = history.CanRedo && !isTracking;
            undoItem.Text = history.CanUndo ? "Undo " + history.UndoLabel : "Undo";
            redoItem.Text = history.CanRedo ? "Redo " + history.RedoLabel : "Redo";
        }

        private void UndoAction()
        {
            if (isTracking || currentVideo == null) return;

            FlushPendingCommit();

            string state = history.Undo();
            if (state == null)
            {
                trackStatusLabel.Text = "Nothing to undo";
                return;
            }

            RestoreState(state);
            trackStatusLabel.Text = "Undid: " + history.RedoLabel;
        }

        private void RedoAction()
        {
            if (isTracking || currentVideo == null) return;

            FlushPendingCommit();

            string state = history.Redo();
            if (state == null)
            {
                trackStatusLabel.Text = "Nothing to redo";
                return;
            }

            RestoreState(state);
            trackStatusLabel.Text = "Redid: " + history.UndoLabel;
        }

        private void RestoreState(string json)
        {
            restoring = true;

            try
            {
                ProjectData data = ProjectFile.Parse(json);
                int selectedId = selectedTracker != null ? selectedTracker.Id : -1;

                trackers.Clear();                // the timeline shares this list, so never reassign it
                trackers.AddRange(data.Trackers);

                // IDs never go backwards, so a new region can't reuse a colour/name of an undone one
                foreach (Tracker t in trackers)
                    nextTrackerId = Math.Max(nextTrackerId, t.Id + 1);

                selectedTracker = trackers.FirstOrDefault(t => t.Id == selectedId);
                timeline.SelectedTracker = selectedTracker;

                RefreshTrackerList();
                UpdatePropertiesPanel();

                if (currentFrame != null && !currentFrame.Empty())
                    UpdateFrameBitmap();

                UpdateUndoMenu();
                timeline.Invalidate();
                videoPreview.Invalidate();
            }
            finally
            {
                restoring = false;
            }
        }

        private string PickProjectFile()
        {
            string start = lastProjectFolder;

            if (start == null && projectPath != null)
                start = Path.GetDirectoryName(projectPath);
            if (start == null && currentVideo != null)
                start = Path.GetDirectoryName(currentVideo.FilePath);
            if (start == null)
                start = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            using (var dlg = new ProjectBrowserDialog(start))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return null;

                lastProjectFolder = Path.GetDirectoryName(dlg.SelectedPath);
                return dlg.SelectedPath;
            }
        }

        // A position to base a new area on: this frame's region, or the tracker's first known one
        private TrackerRegion? ReferenceRegionFor(Tracker t)
        {
            TrackerRegion? r = t.GetDisplayRegionAt(currentFrameIndex);
            if (r.HasValue) return r;

            foreach (var kv in t.Frames.OrderBy(k => k.Key))
                if (!kv.Value.Lost)
                    return kv.Value.Region;

            return null;
        }

        private void ResetAreaToRegion(EffectLayer fx, TrackerRegion reg)
        {
            fx.AreaOffsetX = 0;
            fx.AreaOffsetY = 0;
            fx.AreaWidth = reg.Width;
            fx.AreaHeight = reg.Height;
            fx.AreaAngle = 0;
            fx.AreaRefWidth = reg.Width;
            fx.AreaRefHeight = reg.Height;
        }

        // Shows the area in real pixels for the current frame (scaled from the stored reference size)
        private void UpdateAreaPanel()
        {
            if (areaCheck == null) return;

            updatingArea = true;
            try
            {
                EffectLayer fx = CurrentEffect;
                bool on = fx != null;
                bool used = on && fx.UseArea;

                areaCheck.Visible = on;
                areaCheck.Enabled = !isTracking;
                areaPanel.Visible = used;

                if (on) areaCheck.Checked = fx.UseArea;
                if (!used) return;

                TrackerRegion? reg = selectedTracker != null
                    ? selectedTracker.GetDisplayRegionAt(currentFrameIndex) : null;
                bool has = reg.HasValue && !isTracking;

                foreach (NumericUpDown n in new[] { areaX, areaY, areaW, areaH, areaAngle })
                    n.Enabled = has;
                areaDrawButton.Enabled = areaResetButton.Enabled = areaEditButton.Enabled = has;

                double sx = 1, sy = 1;
                if (reg.HasValue && fx.AreaRefWidth > 0 && fx.AreaRefHeight > 0)
                {
                    sx = reg.Value.Width / fx.AreaRefWidth;
                    sy = reg.Value.Height / fx.AreaRefHeight;
                }

                SetNumber(areaX, fx.AreaOffsetX * sx);
                SetNumber(areaY, fx.AreaOffsetY * sy);
                SetNumber(areaW, fx.AreaWidth * sx);
                SetNumber(areaH, fx.AreaHeight * sy);
                SetNumber(areaAngle, fx.AreaAngle);
            }
            finally
            {
                updatingArea = false;
            }
        }

        private static void SetNumber(NumericUpDown n, double v)
        {
            decimal d = (decimal)Math.Round(v);
            n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, d));
        }

        private void SetAreaMode(bool on)
        {
            drawAreaMode = on;
            if (!on) areaDragging = false;

            videoPreview.Cursor = (on || pickingColour) ? Cursors.Cross : Cursors.Default;
            if (areaDrawButton != null)
                areaDrawButton.Text = on ? "Cancel drawing" : "Draw area on video";

            videoPreview.Invalidate();
        }

        private void FinishAreaDraw()
        {
            areaDragging = false;
            SetAreaMode(false);

            EffectLayer fx = CurrentEffect;
            TrackerRegion? regN = selectedTracker != null
                ? selectedTracker.GetDisplayRegionAt(currentFrameIndex) : null;

            if (fx == null || !regN.HasValue || drawRectangle.Width < 5 || drawRectangle.Height < 5)
                return;

            PointF p1 = ClampToVideo(ControlToVideo(drawRectangle.Location));
            PointF p2 = ClampToVideo(ControlToVideo(new System.Drawing.Point(
                drawRectangle.Right, drawRectangle.Bottom)));

            float w = p2.X - p1.X, h = p2.Y - p1.Y;
            if (w < 2 || h < 2) return;

            TrackerRegion reg = regN.Value;

            // Where the drawn box sits relative to the region, in the region's own axes
            double dx = (p1.X + p2.X) / 2.0 - reg.CenterX;
            double dy = (p1.Y + p2.Y) / 2.0 - reg.CenterY;
            double th = reg.Rotation * Math.PI / 180.0;
            double cos = Math.Cos(th), sin = Math.Sin(th);

            fx.AreaOffsetX = dx * cos + dy * sin;
            fx.AreaOffsetY = -dx * sin + dy * cos;
            fx.AreaWidth = w;
            fx.AreaHeight = h;
            fx.AreaAngle = -reg.Rotation;          // the drawn box is upright on the screen
            fx.AreaRefWidth = reg.Width;
            fx.AreaRefHeight = reg.Height;
            fx.UseArea = true;
            SetAreaEdit(true);

            UpdateAreaPanel();
            RefreshEffectPreview();
            videoPreview.Invalidate();
            CommitUndo("Draw effect area");
        }

        private void SetAreaEdit(bool on)
        {
            if (on) SetAreaMode(false);          // drawing a new box and editing are exclusive

            areaEditMode = on;
            if (!on)
            {
                activeAreaHandle = -1;
                areaMoving = false;
            }

            if (areaEditButton != null)
                areaEditButton.Text = on ? "Finish editing area" : "Edit area on video";

            videoPreview.Invalidate();
        }

        // Stores a world-space (video pixel) area back into the effect's region-relative values
        private void ApplyAreaWorld(EffectLayer fx, TrackerRegion reg, TrackerRegion world)
        {
            fx.RebaseTo(reg.Width, reg.Height);     // so the stored pixels are exact for this region size

            double dx = world.CenterX - reg.CenterX, dy = world.CenterY - reg.CenterY;
            double th = reg.Rotation * Math.PI / 180.0;
            double cos = Math.Cos(th), sin = Math.Sin(th);

            fx.AreaOffsetX = dx * cos + dy * sin;
            fx.AreaOffsetY = -dx * sin + dy * cos;
            fx.AreaWidth = world.Width;
            fx.AreaHeight = world.Height;

            double angle = world.Rotation - reg.Rotation;
            while (angle > 180) angle -= 360;
            while (angle < -180) angle += 360;
            fx.AreaAngle = angle;
        }

    }
}



