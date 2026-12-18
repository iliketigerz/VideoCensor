using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VideoCensor
{
    public class UndoHistory
    {
        private class Entry
        {
            public byte[] Data;
            public string Label;
        }

        private const int MaxSteps = 200;
        private const long MaxBytes = 300L * 1024 * 1024;

        private readonly List<Entry> undo = new List<Entry>();
        private readonly List<Entry> redo = new List<Entry>();
        private string current = "";

        public bool CanUndo { get { return undo.Count > 0; } }
        public bool CanRedo { get { return redo.Count > 0; } }
        public string UndoLabel { get { return undo.Count > 0 ? undo[undo.Count - 1].Label : null; } }
        public string RedoLabel { get { return redo.Count > 0 ? redo[redo.Count - 1].Label : null; } }

        public void Reset(string state)
        {
            undo.Clear();
            redo.Clear();
            current = state;
        }

        // Records 'newState' as the result of the action 'label'. False if nothing changed.
        public bool Commit(string newState, string label)
        {
            if (newState == current)
                return false;

            undo.Add(new Entry { Data = Pack(current), Label = label });
            redo.Clear();
            current = newState;
            Trim();
            return true;
        }

        // Each returns the state to restore, or null if there is nothing to do
        public string Undo()
        {
            if (undo.Count == 0) return null;

            Entry e = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            redo.Add(new Entry { Data = Pack(current), Label = e.Label });
            current = Unpack(e.Data);
            return current;
        }

        public string Redo()
        {
            if (redo.Count == 0) return null;

            Entry e = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            undo.Add(new Entry { Data = Pack(current), Label = e.Label });
            current = Unpack(e.Data);
            return current;
        }

        private void Trim()
        {
            long total = 0;
            foreach (Entry e in undo) total += e.Data.Length;

            while (undo.Count > 1 && (undo.Count > MaxSteps || total > MaxBytes))
            {
                total -= undo[0].Data.Length;
                undo.RemoveAt(0);
            }
        }

        private static byte[] Pack(string s)
        {
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true))
                {
                    byte[] raw = Encoding.UTF8.GetBytes(s);
                    gz.Write(raw, 0, raw.Length);
                }
                return ms.ToArray();
            }
        }

        private static string Unpack(byte[] data)
        {
            using (var input = new MemoryStream(data))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }
    }
}