using System.Collections.Generic;
using System.Windows.Forms;
using OpenCvSharp;

namespace VideoCensor
{
    public class BufferedPictureBox : PictureBox
    {
        public BufferedPictureBox()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    // Recently decoded frames, least-recently-used eviction, capped by bytes
    public class FrameCache
    {
        private readonly Dictionary<long, LinkedListNode<KeyValuePair<long, Mat>>> map =
            new Dictionary<long, LinkedListNode<KeyValuePair<long, Mat>>>();
        private readonly LinkedList<KeyValuePair<long, Mat>> order =
            new LinkedList<KeyValuePair<long, Mat>>();
        private readonly long maxBytes;
        private long bytes;

        public FrameCache(long maxBytes) { this.maxBytes = maxBytes; }

        public bool TryCopyTo(long frame, Mat dest)
        {
            if (!map.TryGetValue(frame, out var node))
                return false;

            order.Remove(node);
            order.AddFirst(node);
            node.Value.Value.CopyTo(dest);
            return true;
        }

        public void Add(long frame, Mat src)
        {
            if (map.ContainsKey(frame) || src.Empty())
                return;

            Mat copy = src.Clone();
            map[frame] = order.AddFirst(new KeyValuePair<long, Mat>(frame, copy));
            bytes += copy.Total() * copy.ElemSize();

            while (bytes > maxBytes && order.Last != null)
            {
                var last = order.Last.Value;
                order.RemoveLast();
                map.Remove(last.Key);
                bytes -= last.Value.Total() * last.Value.ElemSize();
                last.Value.Dispose();
            }
        }

        public void Clear()
        {
            foreach (var kv in order) kv.Value.Dispose();
            order.Clear();
            map.Clear();
            bytes = 0;
        }
    }
}