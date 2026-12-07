
using OpenCvSharp;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

        private TrackBar timelineSlider;
        private Label timeLabel;
        private bool isUpdatingTimeline;
        private long totalVideoFrames;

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


        public Form1()
        {
            InitializeComponent();
            InitialiseInterface();
        }

        private void InitialiseInterface()
        {
            Text = "VideoCensor";
            Size = new System.Drawing.Size(1280, 800);
            MinimumSize = new System.Drawing.Size(900, 600);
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
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));

            Controls.Add(mainLayout);

            // Video preview
            var previewPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Black,
                Margin = new Padding(5)
            };

            videoPreview = new PictureBox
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
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(45, 45, 45),
                Padding = new Padding(10)
            };

            var propertiesLabel = new Label
            {
                Text = "Trackers & Properties",
                Dock = DockStyle.Top,
                Height = 30
            };

            propertiesPanel.Controls.Add(propertiesLabel);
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
                Location = new System.Drawing.Point(10, 10),
                AutoSize = true
            };

            timelineSlider = new TrackBar
            {
                Location = new System.Drawing.Point(10, 35),
                Width = timelinePanel.ClientSize.Width - 20,
                Height = 45,
                Minimum = 0,
                Maximum = 100,
                TickStyle = TickStyle.None,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            timelineSlider.Scroll += TimelineSlider_Scroll;

            timelinePanel.Controls.Add(timeLabel);
            timelinePanel.Controls.Add(timelineSlider);

            timelinePanel.Resize += (s, e) =>
            {
                timelineSlider.Width = timelinePanel.ClientSize.Width - 20;
            };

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

            var playButton = new Button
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

            playButton.Click += (s, e) =>
            {
                isPlaying = !isPlaying;
                playButton.Text = isPlaying ? "Pause" : "Play";
            };

            nextButton.Click += (s, e) => SeekFrame(1);

            playbackPanel.Controls.Add(previousButton);
            playbackPanel.Controls.Add(playButton);
            playbackPanel.Controls.Add(nextButton);

            frameCounter = new Label
            {
                Text = "Frame: 0",
                AutoSize = true,
                Location = new System.Drawing.Point(195, 18),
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
                AutoSize = true,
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

            FormClosing += (s, e) => { if (trackingCts != null) trackingCts.Cancel(); };

            mainLayout.Controls.Add(playbackPanel, 1, 1);

            currentFrame = new OpenCvSharp.Mat();

            playbackTimer = new System.Windows.Forms.Timer();
            playbackTimer.Interval = 33;
            playbackTimer.Tick += PlaybackTimer_Tick;
            playbackTimer.Start();
        }

        private void OpenVideo(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Filter = "Video Files|*.mp4;*.mkv;*.avi;*.mov|All Files|*.*";

                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                if (videoCapture != null)
                    videoCapture.Dispose();

                videoCapture = new OpenCvSharp.VideoCapture(
    dialog.FileName,
    OpenCvSharp.VideoCaptureAPIs.FFMPEG);

                if (!videoCapture.IsOpened())
                {
                    MessageBox.Show("Unable to open video.");
                    return;
                }

                currentVideo = new VideoFile
                {
                    FilePath = dialog.FileName,
                    FileName = System.IO.Path.GetFileName(dialog.FileName)
                };

                videoFps = videoCapture.Get(OpenCvSharp.VideoCaptureProperties.Fps);

                if (videoFps <= 0)
                    videoFps = 30;

                playbackTimer.Interval = Math.Max(1, (int)(1000 / videoFps));

                totalVideoFrames = (long)videoCapture.Get(
    OpenCvSharp.VideoCaptureProperties.FrameCount);

                timelineSlider.Maximum = (int)Math.Max(0, totalVideoFrames - 1);
                timelineSlider.Value = 0;

                currentFrameIndex = 0;
                isPlaying = false;

                videoInfoLabel.Visible = false;
                videoPreview.Visible = true;

                DisplayNextFrame();
            }
        }

        private void PlaybackTimer_Tick(object sender, EventArgs e)
        {
            if (!isPlaying)
                return;

            double totalFrames = videoCapture.Get(
                OpenCvSharp.VideoCaptureProperties.FrameCount);

            if (currentFrameIndex >= totalFrames - 1)
            {
                isPlaying = false;
                return;
            }

            DisplayNextFrame();
        }

        private void DisplayNextFrame()
        {
            if (videoCapture == null)
                return;

            if (!videoCapture.Read(currentFrame) || currentFrame.Empty())
            {
                isPlaying = false;

                MessageBox.Show(
                    "Failed to decode frame.\n\n" +
                    "Current frame: " + currentFrameIndex + "\n" +
                    "Decoder position: " +
                    videoCapture.Get(OpenCvSharp.VideoCaptureProperties.PosFrames) + "\n" +
                    "Reported total frames: " + totalVideoFrames + "\n" +
                    "FPS: " + videoFps);

                return;
            }

            currentFrameIndex = (long)videoCapture.Get(
                OpenCvSharp.VideoCaptureProperties.PosFrames) - 1;

            byte[] imageData = currentFrame.ToBytes(".bmp");

            using (var stream = new System.IO.MemoryStream(imageData))
            using (var bitmap = new Bitmap(stream))
            {
                var oldImage = videoPreview.Image;
                videoPreview.Image = new Bitmap(bitmap);

                if (oldImage != null)
                    oldImage.Dispose();
            }

            frameCounter.Text = "Frame: " + currentFrameIndex;

            isUpdatingTimeline = true;
            timelineSlider.Value = (int)Math.Max(
                timelineSlider.Minimum,
                Math.Min(currentFrameIndex, timelineSlider.Maximum));
            isUpdatingTimeline = false;

            double currentSeconds = currentFrameIndex / videoFps;
            double totalSeconds = totalVideoFrames / videoFps;

            timeLabel.Text = string.Format(
                "{0:00}:{1:00} / {2:00}:{3:00}",
                (int)currentSeconds / 60,
                (int)currentSeconds % 60,
                (int)totalSeconds / 60,
                (int)totalSeconds % 60);

            videoPreview.Invalidate();
        }

        private void SeekFrame(int offset)
        {
            if (videoCapture == null)
                return;

            isPlaying = false;

            double totalFrames = videoCapture.Get(
                OpenCvSharp.VideoCaptureProperties.FrameCount);

            long targetFrame = currentFrameIndex + offset;

            if (targetFrame < 0)
                targetFrame = 0;

            if (targetFrame >= totalFrames)
                targetFrame = (long)totalFrames - 1;

            videoCapture.Set(
                OpenCvSharp.VideoCaptureProperties.PosFrames,
                targetFrame);

            DisplayNextFrame();
        }

        private void TimelineSlider_Scroll(object sender, EventArgs e)
        {
            if (isUpdatingTimeline || videoCapture == null)
                return;

            SeekToFrame(timelineSlider.Value);
        }

        private void SeekToFrame(long targetFrame)
        {
            if (videoCapture == null)
                return;

            isPlaying = false;

            targetFrame = Math.Max(0, Math.Min(
                targetFrame, totalVideoFrames - 1));

            videoCapture.Set(
                OpenCvSharp.VideoCaptureProperties.PosFrames,
                targetFrame);

            DisplayNextFrame();
        }


        private void VideoPreview_MouseDown(object sender, MouseEventArgs e)
        {
            if (isTracking) return;

            if (e.Button != MouseButtons.Left || currentFrame == null ||
                currentFrame.Empty())
                return;

            RectangleF display = GetVideoDisplayRect();
            PointF videoPoint = ControlToVideo(e.Location);

            // Resize handles first (hit-tested in control space)
            if (selectedTracker != null)
            {
                TrackerRegion? region = selectedTracker.GetRegionAt(currentFrameIndex);

                if (region.HasValue && Math.Abs(region.Value.Rotation) < 0.01f)
                {
                    Rectangle[] handles = GetResizeHandles(
                        RegionToControlRect(region.Value));

                    for (int i = 0; i < handles.Length; i++)
                    {
                        if (handles[i].Contains(e.Location))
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
                TrackerRegion? region = tracker.GetRegionAt(currentFrameIndex);

                if (!region.HasValue)
                    continue;

                if (region.Value.Contains(videoPoint))
                {
                    selectedTracker = tracker;
                    isMovingTracker = true;
                    moveStart = videoPoint;
                    originalRegion = region.Value;

                    videoPreview.Invalidate();
                    return;
                }
            }

            selectedTracker = null;

            if (display.Contains(e.Location))
            {
                isDrawingTracker = true;
                drawStart = e.Location;
                drawRectangle = Rectangle.Empty;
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

                TrackerRegion resized = ResizeRegion(
                    originalRegion,
                    p.X - moveStart.X,
                    p.Y - moveStart.Y,
                    activeResizeHandle);

                selectedTracker.SetKeyframe(
                    currentFrameIndex, resized, KeyframeSource.Manual);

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

            int id = nextTrackerId++;

            Tracker tracker = new Tracker
            {
                Id = id,
                Name = "Tracker " + id,
                StartFrame = currentFrameIndex,
                EndFrame = totalVideoFrames - 1,
                Color = GetTrackerColor(id)
            };

            tracker.SetKeyframe(
                currentFrameIndex,
                TrackerRegion.FromRect(left, top, right - left, bottom - top),
                KeyframeSource.Manual);

            trackers.Add(tracker);
            selectedTracker = tracker;

            videoPreview.Invalidate();
        }


        private void VideoPreview_Paint(object sender, PaintEventArgs e)
        {
            if (GetVideoDisplayRect().IsEmpty)
                return;

            foreach (Tracker tracker in trackers)
            {
                TrackerRegion? region = tracker.GetRegionAt(currentFrameIndex);

                if (!region.HasValue)
                    continue;

                PointF[] corners = Array.ConvertAll(
                    region.Value.GetCorners(), VideoToControl);

                using (Pen pen = new Pen(
                    tracker.Color,
                    tracker == selectedTracker ? 3 : 2))
                {
                    if (!tracker.HasDataAt(currentFrameIndex))
                        pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;

                    e.Graphics.DrawPolygon(pen, corners);
                }

                // Handles only for unrotated regions until rotation editing is added
                if (tracker == selectedTracker &&
                    Math.Abs(region.Value.Rotation) < 0.01f)
                {
                    RectangleF r = RegionToControlRect(region.Value);

                    foreach (Rectangle handle in GetResizeHandles(r))
                    {
                        e.Graphics.FillRectangle(Brushes.White, handle);
                        e.Graphics.DrawRectangle(Pens.Black, handle);
                    }
                }
            }

            if (isDrawingTracker && !drawRectangle.IsEmpty)
            {
                using (Pen pen = new Pen(Color.White, 2))
                {
                    e.Graphics.DrawRectangle(pen, drawRectangle);
                }
            }
        }

        private async void StartTracking(int direction)
        {
            if (isTracking || selectedTracker == null || currentVideo == null)
                return;

            TrackerRegion? start = selectedTracker.GetRegionAt(currentFrameIndex);

            if (!start.HasValue)
            {
                MessageBox.Show("Select a tracker that has a region on this frame.");
                return;
            }

            Tracker tracker = selectedTracker;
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

            trackingCts = new CancellationTokenSource();
            CancellationToken token = trackingCts.Token;
            SetTrackingUi(true);

            var progress = new Progress<TrackProgress>(p =>
            {
                tracker.SetKeyframe(p.Frame, p.Region, KeyframeSource.Tracked);
                if (p.Frame < tracker.StartFrame) tracker.StartFrame = p.Frame;
                if (p.Frame > tracker.EndFrame) tracker.EndFrame = p.Frame;

                trackStatusLabel.Text = "Tracking... frame " + p.Frame;
                videoPreview.Invalidate();
            });

            TrackResult result;

            try
            {
                result = await Task.Run(() => RegionTracker.Run(
                    path, start.Value, startFrame, direction, stop,
                    keyframes, total, token, progress));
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
                ApplyLost(tracker, result.EventFrame, direction);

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

            SeekToFrame(result.LastGoodFrame);
        }

        private void ApplyLost(Tracker tracker, long lostFrame, int direction)
        {
            long first = lostFrame;

            if (direction < 0)
            {
                // Backwards: the lost span runs from the previous existing data
                // up to the lost frame, so mark it from its first frame.
                long prevKey = -1;
                foreach (long k in tracker.Frames.Keys)
                    if (k < lostFrame && k > prevKey)
                        prevKey = k;

                if (prevKey >= 0)
                    first = prevKey + 1;
            }

            // A single lost marker holds until the next frame that has data
            tracker.MarkLostRange(first, first);
        }

        private void SetTrackingUi(bool busy)
        {
            isTracking = busy;
            trackBackButton.Enabled = !busy;
            trackForwardButton.Enabled = !busy;
            markStopButton.Enabled = !busy;
            stopTrackButton.Enabled = busy;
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

        private Rectangle[] GetResizeHandles(RectangleF r)
        {
            int h = HandleSize;
            int left = (int)Math.Round(r.Left);
            int top = (int)Math.Round(r.Top);
            int right = (int)Math.Round(r.Right);
            int bottom = (int)Math.Round(r.Bottom);

            return new Rectangle[]
            {
        new Rectangle(left - h / 2, top - h / 2, h, h),
        new Rectangle(right - h / 2, top - h / 2, h, h),
        new Rectangle(left - h / 2, bottom - h / 2, h, h),
        new Rectangle(right - h / 2, bottom - h / 2, h, h)
            };
        }

        private TrackerRegion ResizeRegion(
    TrackerRegion original, float dx, float dy, int handle)
        {
            float left = original.CenterX - original.Width / 2f;
            float top = original.CenterY - original.Height / 2f;
            float right = left + original.Width;
            float bottom = top + original.Height;

            if (handle == 0 || handle == 2) left += dx;
            if (handle == 1 || handle == 3) right += dx;
            if (handle == 0 || handle == 1) top += dy;
            if (handle == 2 || handle == 3) bottom += dy;

            if (right - left < 5 || bottom - top < 5)
                return original;

            TrackerRegion result = TrackerRegion.FromRect(
                left, top, right - left, bottom - top);
            result.Rotation = original.Rotation;
            result.Shape = original.Shape;
            return result;
        }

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

        private RectangleF RegionToControlRect(TrackerRegion r)
        {
            RectangleF d = GetVideoDisplayRect();
            float scale = d.Width / currentFrame.Width;

            return new RectangleF(
                d.X + (r.CenterX - r.Width / 2f) * scale,
                d.Y + (r.CenterY - r.Height / 2f) * scale,
                r.Width * scale,
                r.Height * scale);
        }



    }
}



