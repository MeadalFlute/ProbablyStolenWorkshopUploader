using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ProbablyStolenWorkshopUploader.Studio.Services;

namespace ProbablyStolenWorkshopUploader.Studio.Controls
{
    public sealed class DiffRow
    {
        public string Kind { get; set; }
        public string Text { get; set; }
        public string OldNumber { get; set; }
        public string NewNumber { get; set; }
        public string Marker { get; set; }
    }

    public partial class DiffView : UserControl
    {
        public DiffView()
        {
            InitializeComponent();
        }

        public void SetDiff(string caption, string oldText, string newText)
        {
            Caption.Text = caption ?? "差异";
            var lines = DiffEngine.Compute(oldText, newText);
            var rows = lines.Select(line => new DiffRow
            {
                Kind = line.Kind.ToString(),
                Text = line.Text,
                OldNumber = line.OldNumber > 0 ? line.OldNumber.ToString() : "",
                NewNumber = line.NewNumber > 0 ? line.NewNumber.ToString() : "",
                Marker = line.Kind == DiffKind.Added ? "+" : line.Kind == DiffKind.Removed ? "−" : ""
            }).ToList();
            var added = lines.Count(l => l.Kind == DiffKind.Added);
            var removed = lines.Count(l => l.Kind == DiffKind.Removed);
            Summary.Text = added == 0 && removed == 0 ? "无差异" : "+" + added + "  −" + removed;
            Lines.ItemsSource = rows;
            Empty.Visibility = added == 0 && removed == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        public void SetRows(IEnumerable<DiffRow> rows, string summary)
        {
            var list = rows.ToList();
            Lines.ItemsSource = list;
            Summary.Text = summary ?? "";
            Empty.Visibility = list.Count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }
    }
}
