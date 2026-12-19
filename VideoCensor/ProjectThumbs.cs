using System;
using System.IO;
using OpenCvSharp;

namespace VideoCensor
{
    public static class ProjectThumbs
    {
        public static string ThumbPath(string projectPath) { return projectPath + ".jpg"; }

        public static void Save(string projectPath, Mat frame)
        {
            try
            {
                if (frame == null || frame.Empty()) return;

                double scale = Math.Min(1.0, 320.0 / frame.Width);
                using (var small = new Mat())
                {
                    Cv2.Resize(frame, small, new OpenCvSharp.Size(), scale, scale,
                        InterpolationFlags.Area);
                    File.WriteAllBytes(ThumbPath(projectPath), small.ToBytes(".jpg"));
                }
            }
            catch { }       // a missing preview must never block saving
        }

        public static System.Drawing.Bitmap Load(string projectPath, bool createIfMissing)
        {
            string t = ThumbPath(projectPath);

            if (!File.Exists(t) && createIfMissing)
                CreateFromVideo(projectPath);

            if (!File.Exists(t)) return null;

            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(t)))
                using (var b = new System.Drawing.Bitmap(ms))
                    return new System.Drawing.Bitmap(b);
            }
            catch { return null; }
        }

        private static void CreateFromVideo(string projectPath)
        {
            try
            {
                ProjectData data = ProjectFile.Load(projectPath);
                string video = ProjectFile.ResolveVideo(data, projectPath);
                if (video == null) return;

                using (var cap = new VideoCapture(video, VideoCaptureAPIs.FFMPEG))
                using (var frame = new Mat())
                {
                    if (!cap.IsOpened()) return;

                    if (data.CurrentFrame > 0)
                        cap.Set(VideoCaptureProperties.PosFrames, data.CurrentFrame);

                    if (!cap.Read(frame) || frame.Empty())
                    {
                        cap.Set(VideoCaptureProperties.PosFrames, 0);
                        if (!cap.Read(frame) || frame.Empty()) return;
                    }

                    Save(projectPath, frame);
                }
            }
            catch { }
        }
    }
}