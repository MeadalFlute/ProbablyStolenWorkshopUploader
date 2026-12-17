using System;
using System.Drawing;
using System.Windows.Forms;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal sealed class TextPreviewDialog : Form
    {
        private readonly TextBox box;
        internal string EditedText => box.Text;

        internal TextPreviewDialog(string title, string heading, string text, string acceptText, bool editable = false)
        {
            Text = title;
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(820, 560);
            MinimumSize = new Size(620, 400);
            ShowIcon = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));

            var header = new Label
            {
                Text = heading,
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 10, 12, 4),
                AutoEllipsis = true
            };
            box = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = !editable,
                AcceptsReturn = editable,
                MaxLength = 0,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9F),
                Text = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n"),
                Margin = new Padding(12, 0, 12, 0)
            };
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(12, 10, 12, 10)
            };
            var accept = new Button { Text = acceptText, DialogResult = DialogResult.OK, Width = 140, Height = 32 };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 90, Height = 32 };
            buttons.Controls.Add(accept);
            buttons.Controls.Add(cancel);

            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(box, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);
            if (!editable) AcceptButton = accept;
            else ActiveControl = box;
            CancelButton = cancel;
        }
    }
}
