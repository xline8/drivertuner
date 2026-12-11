using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using DriverTuner.App.Dialogs;
using DriverTuner.App.ViewModels;
using DriverTuner.Core.Applier;
using DriverTuner.Core.Models;
using Microsoft.Win32;
using TextBox = System.Windows.Controls.TextBox;
using UiMessageBox = Wpf.Ui.Controls.MessageBox;
using UiMessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace DriverTuner.App.Infrastructure;

public sealed class WpfAppInteractionAdapter(
    Window owner,
    Action navigateToBuildProfile,
    Action navigateToHistory) : IAppInteractionSeam
{
    public async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string cancelButtonText = "Cancel")
    {
        var box = new UiMessageBox
        {
            Title = title,
            Content = CreateSelectableDialogText(message),
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = cancelButtonText,
            Owner = owner
        };
        return await box.ShowDialogAsync() == UiMessageBoxResult.Primary;
    }

    public async Task<bool> ConfirmApplyAsync(string title, string message, string primaryButtonText, object bindingSource)
    {
        var panel = new StackPanel { MaxWidth = 420 };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14),
            Foreground = (Brush)owner.FindResource("PrimaryTextBrush")
        });

        var restoreCheck = new CheckBox
        {
            Content = "Create Windows restore point before writing",
            Margin = new Thickness(0, 0, 0, 8)
        };
        restoreCheck.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(MainViewModel.CreateRestorePoint))
        {
            Source = bindingSource,
            Mode = BindingMode.TwoWay
        });
        panel.Children.Add(restoreCheck);

        var watchdogCheck = new CheckBox
        {
            Content = "Restart display driver with 15-second auto-revert if screen is unstable"
        };
        watchdogCheck.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(MainViewModel.LiveRestartDriver))
        {
            Source = bindingSource,
            Mode = BindingMode.TwoWay
        });
        panel.Children.Add(watchdogCheck);

        var box = new UiMessageBox
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = "Cancel",
            Owner = owner
        };
        return await box.ShowDialogAsync() == UiMessageBoxResult.Primary;
    }

    public Task ShowNoticeAsync(string title, string message, string closeButtonText = "Close")
    {
        var box = new UiMessageBox
        {
            Title = title,
            Content = CreateSelectableDialogText(message),
            CloseButtonText = closeButtonText,
            Owner = owner
        };
        return box.ShowDialogAsync();
    }

    public string? BrowseFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    public string? BrowseFile(string title, string filter, string? initialDirectory = null)
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Filter = filter
        };
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            dlg.InitialDirectory = initialDirectory;
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public void NavigateToBuildProfile() => navigateToBuildProfile();
    public void NavigateToHistory() => navigateToHistory();

    public Task<(bool Kept, string Message)> ConfirmAsync(WatchdogSession session, ApplyResult applyResult)
    {
        var dlg = new WatchdogDialog(session, applyResult.RebootTriggerKeys) { Owner = owner };
        dlg.ShowDialog();
        return Task.FromResult((dlg.ChangesKept, dlg.OutcomeMessage));
    }

    private TextBox CreateSelectableDialogText(string message)
    {
        var box = new TextBox
        {
            Text = message,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = (Brush)owner.FindResource("PrimaryTextBrush"),
            FontFamily = (FontFamily)owner.FindResource("BodyFont"),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            MaxHeight = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0)
        };
        TextBlock.SetLineHeight(box, 20);
        return box;
    }
}
