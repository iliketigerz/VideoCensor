using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace VideoCensor
{
    public class VideoFile
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }

        public bool IsLoaded
        {
            get { return !string.IsNullOrEmpty(FilePath); }
        }
    }
}

