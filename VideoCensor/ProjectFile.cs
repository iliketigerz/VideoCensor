using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VideoCensor
{
    public class ProjectData
    {
        public int Version { get; set; } = 1;
        public string VideoPath { get; set; }
        public string VideoRelativePath { get; set; }
        public long VideoFrameCount { get; set; }
        public double VideoFps { get; set; }
        public long CurrentFrame { get; set; }
        public int NextTrackerId { get; set; } = 1;
        public int ShowEffectsMode { get; set; }
        public List<Tracker> Trackers { get; set; } = new List<Tracker>();
    }

    public static class ProjectFile
    {
        public const string Extension = ".vcproj";

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() }
        };

        public static string Serialize(ProjectData data)
        {
            return JsonSerializer.Serialize(data, Options);
        }

        public static void Save(string path, ProjectData data)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                data.VideoRelativePath = Path.GetRelativePath(dir, data.VideoPath);
            }
            catch
            {
                data.VideoRelativePath = null;
            }

            string temp = path + ".tmp";
            File.WriteAllText(temp, Serialize(data));
            File.Move(temp, path, true);
        }

        public static ProjectData Load(string path)
        {
            return Parse(File.ReadAllText(path));
        }

        public static ProjectData Parse(string json)
        {
            var data = JsonSerializer.Deserialize<ProjectData>(json, Options);

            if (data == null)
                throw new InvalidDataException("The project file is empty.");

            if (data.Version > 1)
                throw new InvalidDataException("This project was saved by a newer version.");

            if (data.Trackers == null)
                data.Trackers = new List<Tracker>();

            foreach (Tracker t in data.Trackers)
            {
                if (t.Frames == null) t.Frames = new Dictionary<long, TrackerFrame>();
                if (t.Effects == null) t.Effects = new List<EffectLayer>();
                if (t.Name == null) t.Name = "Tracker " + t.Id;
                if (t.Tracking == null) t.Tracking = new TrackingSettings();
                if (t.ColourTrack == null) t.ColourTrack = new ColourTrackingSettings();
                t.ColourTrack.Sanitise();
                t.EnsureSections();
                t.Tracking.Sanitise();
                foreach (EffectLayer fx in t.Effects)
                    fx.Sanitise();
            }

            return data;
        }

        // Returns null if the video can't be found
        public static string ResolveVideo(ProjectData data, string projectPath)
        {
            if (!string.IsNullOrEmpty(data.VideoRelativePath))
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(projectPath));
                string candidate = Path.GetFullPath(Path.Combine(dir, data.VideoRelativePath));
                if (File.Exists(candidate))
                    return candidate;
            }

            if (!string.IsNullOrEmpty(data.VideoPath) && File.Exists(data.VideoPath))
                return data.VideoPath;

            return null;
        }
    }
}