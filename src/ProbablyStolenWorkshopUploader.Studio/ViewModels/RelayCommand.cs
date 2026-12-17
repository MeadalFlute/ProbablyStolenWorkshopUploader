using System;
using System.Windows.Input;

namespace ProbablyStolenWorkshopUploader.Studio.ViewModels
{
    /// <summary>Minimal ICommand so row templates can trigger view-model actions.</summary>
    public sealed class RelayCommand : ICommand
    {
        private readonly Action action;

        public RelayCommand(Action action) { this.action = action; }

        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter) => action?.Invoke();
    }
}
