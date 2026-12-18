using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VideoCensor
{
    public class MergeDialog : Form
    {
        private class Item
        {
            public Tracker T;
            public string Text;
            public override string ToString() { return Text; }
        }

        private readonly CheckedListBox list;

        public List<Tracker> CheckedTrackers
        {
            get
            {
                var result = new List<Tracker>();
                foreach (object o in list.CheckedItems)
                    result.Add(((Item)o).T);
                return result;
            }
        }

        public MergeDialog(Tracker self, IEnumerable<Tracker> all)
        {
            Text = "Merge regions";
            ClientSize = new Size(360, 372);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label
            {
                Text = "Merge \"" + self.Name + "\" with:",
                Location = new Point(12, 12),
                Size = new Size(336, 20)
            });

            list = new CheckedListBox
            {
                Location = new Point(12, 38),
                Size = new Size(336, 230),
                CheckOnClick = true
            };

            foreach (Tracker t in all)
            {
                if (t == self) continue;

                bool sameGroup = self.MergeGroup != 0 && t.MergeGroup == self.MergeGroup;
                string text = t.Name;
                if (t.MergeGroup != 0 && !sameGroup)
                    text += "   (currently in another merge group)";

                list.Items.Add(new Item { T = t, Text = text }, sameGroup);
            }
            Controls.Add(list);

            Controls.Add(new Label
            {
                Text = "Merged regions share one effect, taken from the first of them in the " +
                       "Regions list that has one. It is applied across their combined shape, " +
                       "so there are no seams where they overlap. Untick everything to unmerge.",
                ForeColor = SystemColors.GrayText,
                Location = new Point(12, 274),
                Size = new Size(336, 62)
            });

            var ok = new Button
            {
                Text = "OK",
                DialogResult = DialogResult.OK,
                Location = new Point(180, 338),
                Size = new Size(80, 28)
            };
            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(270, 338),
                Size = new Size(80, 28)
            };
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
}