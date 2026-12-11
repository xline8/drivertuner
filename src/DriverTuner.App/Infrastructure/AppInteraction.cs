using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using DriverTuner.Core.Applier;

namespace DriverTuner.App.Infrastructure;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}

public sealed class RelayCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute();
}

public sealed class AsyncRelayCommand(Func<Task> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => true;

    public async void Execute(object? parameter) => await execute();
}

public sealed class AsyncRelayCommand<T>(Func<T, Task> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => parameter is T;

    public async void Execute(object? parameter)
    {
        if (parameter is T typed)
            await execute(typed);
    }
}

/// <summary>
/// Presentation seam isolating native WPF dialogs, file pickers, explorer launch, and navigation
/// from screen ViewModel orchestration.
/// </summary>
public interface IAppInteractionSeam : IWatchdogPrompter
{
    Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string cancelButtonText = "Cancel");
    Task<bool> ConfirmApplyAsync(string title, string message, string primaryButtonText, object bindingSource);
    Task ShowNoticeAsync(string title, string message, string closeButtonText = "Close");
    string? BrowseFolder(string title);
    string? BrowseFile(string title, string filter, string? initialDirectory = null);
    void OpenFolder(string path);
    void NavigateToBuildProfile();
    void NavigateToHistory();
}
