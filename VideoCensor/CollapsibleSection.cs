using System.Drawing;
using System.Windows.Forms;
using System.ComponentModel;

namespace VideoCensor
{
    public class CollapsibleSection : TableLayoutPanel
    {
        private readonly Button header;
        private readonly string title;
        private bool expanded;

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TableLayoutPanel Body { get; private set; }

        public CollapsibleSection(string title, bool startExpanded = true)
        {
            this.title = title;

            ColumnCount = 1;
            RowCount = 2;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(0, 0, 0, 4);
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));

            header = new Button
            {
                Dock = DockStyle.Fill,
                Height = 26,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(70, 70, 78),
                ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Margin = Padding.Empty,
                TabStop = false
            };
            header.FlatAppearance.BorderSize = 0;
            header.Click += (s, e) => Expanded = !Expanded;

            Body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Margin = Padding.Empty,
                Padding = new Padding(6, 4, 6, 6),
                BackColor = Color.FromArgb(52, 52, 52)
            };
            Body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Controls.Add(header, 0, 0);
            Controls.Add(Body, 0, 1);

            Expanded = startExpanded;
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Expanded
        {
            get { return expanded; }
            set
            {
                expanded = value;
                Body.Visible = value;
                header.Text = (value ? "\u25BC  " : "\u25B6  ") + title;
            }
        }

        // stretch = fill the width; otherwise the control keeps its own size
        public void AddItem(Control c, bool stretch = true)
        {
            c.Margin = new Padding(3);
            c.Anchor = stretch ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;

            Body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Body.RowCount = Body.RowStyles.Count;
            Body.Controls.Add(c, 0, Body.RowCount - 1);
        }

        public void AddCaption(string text)
        {
            var label = new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = Color.FromArgb(170, 170, 170)
            };
            AddItem(label, false);
            label.Margin = new Padding(3, 6, 3, 0);
        }
    }
}