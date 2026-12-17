namespace ProbablyStolenWorkshopUploader.Studio.ViewModels
{
    /// <summary>Sidebar row. Kept intentionally small so the list stays cheap to rebuild.</summary>
    internal sealed class ModCardViewModel : ObservableObject
    {
        private string name;
        private string meta;
        private string badge;
        private bool isBound;
        private bool hasChanges;

        public string Name { get => name; set => Set(ref name, value); }
        public string Meta { get => meta; set => Set(ref meta, value); }
        public string Badge { get => badge; set => Set(ref badge, value); }
        public bool IsBound { get => isBound; set => Set(ref isBound, value); }
        public bool HasChanges { get => hasChanges; set => Set(ref hasChanges, value); }

        internal object Mod { get; set; }
        internal string SearchText { get; set; }
    }
}
