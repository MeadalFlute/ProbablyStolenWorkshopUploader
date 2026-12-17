using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using ProbablyStolenWorkshopUploader.Studio.BbCode;

namespace ProbablyStolenWorkshopUploader.Studio.Controls
{
    public partial class BbCodePreview : UserControl
    {
        private readonly BbRenderTheme theme = new BbRenderTheme();

        public BbCodePreview()
        {
            InitializeComponent();
            Empty.Visibility = System.Windows.Visibility.Visible;
        }

        public BbCodeDocument LastDocument { get; private set; }

        public string Title
        {
            get => TitleText.Text;
            set => TitleText.Text = value ?? "";
        }

        public string Subtitle
        {
            get => SubtitleText.Text;
            set => SubtitleText.Text = value ?? "";
        }

        public void Render(string source)
        {
            try
            {
                LastDocument = BbCodeParser.Parse(source);
                var flow = BbCodeRenderer.Build(LastDocument, theme);
                flow.PagePadding = new Thickness(22, 20, 22, 24);
                Viewer.Document = flow;
                Empty.Visibility = string.IsNullOrWhiteSpace(source) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            }
            catch (Exception)
            {
                Viewer.Document = new FlowDocument(new Paragraph(new Run(source ?? "")));
                Empty.Visibility = System.Windows.Visibility.Collapsed;
            }
        }

        public void Clear()
        {
            Viewer.Document = null;
            LastDocument = null;
            Empty.Visibility = System.Windows.Visibility.Visible;
        }
    }
}
