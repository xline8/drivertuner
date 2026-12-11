using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using DriverTuner.App.Infrastructure;
using DriverTuner.App.ViewModels;
using Wpf.Ui.Controls;

namespace DriverTuner.App;

public partial class MainWindow : FluentWindow
{
    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        InitializeComponent();
        var adapter = new WpfAppInteractionAdapter(this, NavigateToBuildProfile, NavigateToHistory);
        ViewModel = new MainViewModel(adapter, action => Dispatcher.InvokeAsync(action));
        DataContext = ViewModel;
        AutomationProperties.SetHelpText(NavHomeBtn, "Current view");

        Loaded += (_, _) => _ = ViewModel.InitializeAsync();
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = ActualWidth < 860;
        SidebarColumn.Width = new GridLength(compact ? 164 : 220);
        var viewPadding = compact ? new Thickness(18, 16, 18, 20) : new Thickness(32, 24, 32, 24);
        HomeViewControl.Padding = new Thickness(0);
        HomeViewControl.SetContentPadding(viewPadding);
        HomeViewControl.SetCompactLayout(compact);
        HistoryViewControl.Padding = viewPadding;
        AdvancedViewControl.Padding = viewPadding;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 || (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control))
        {
            if (ViewModel.IsIdle)
                ViewModel.RefreshCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        switch (e.Key)
        {
            case Key.D1:
                SwitchView(HomeViewControl, NavHomeBtn, HomeViewControl.FocusHeading);
                e.Handled = true;
                break;
            case Key.D2:
                _ = ViewModel.RefreshBackupsIfIdleAsync();
                SwitchView(HistoryViewControl, NavHistoryBtn, HistoryViewControl.FocusHeading);
                e.Handled = true;
                break;
            case Key.D3:
                SwitchView(AdvancedViewControl, NavAdvancedBtn, AdvancedViewControl.FocusHeading);
                e.Handled = true;
                break;
            case Key.S when HomeViewControl.Visibility == Visibility.Visible && ViewModel.HasActiveProfile && ViewModel.IsIdle:
                ViewModel.SaveSelectionCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void SwitchView(UIElement target, Button activeBtn, Action focusHeading)
    {
        HomeViewControl.Visibility = Visibility.Collapsed;
        HistoryViewControl.Visibility = Visibility.Collapsed;
        AdvancedViewControl.Visibility = Visibility.Collapsed;

        NavHomeIndicator.Visibility = Visibility.Collapsed;
        NavHistoryIndicator.Visibility = Visibility.Collapsed;
        NavAdvancedIndicator.Visibility = Visibility.Collapsed;

        foreach (var btn in new[] { NavHomeBtn, NavHistoryBtn, NavAdvancedBtn })
        {
            btn.Tag = null;
            if (btn.Icon is SymbolIcon icon) icon.Filled = false;
            AutomationProperties.SetHelpText(btn, string.Empty);
        }

        target.Visibility = Visibility.Visible;
        activeBtn.Tag = "Active";
        if (activeBtn == NavHomeBtn) NavHomeIndicator.Visibility = Visibility.Visible;
        else if (activeBtn == NavHistoryBtn) NavHistoryIndicator.Visibility = Visibility.Visible;
        else if (activeBtn == NavAdvancedBtn) NavAdvancedIndicator.Visibility = Visibility.Visible;

        if (activeBtn.Icon is SymbolIcon activeIcon) activeIcon.Filled = true;
        AutomationProperties.SetHelpText(activeBtn, "Current view");
        focusHeading();
    }

    private void NavHome_Click(object sender, RoutedEventArgs e) =>
        SwitchView(HomeViewControl, NavHomeBtn, HomeViewControl.FocusHeading);

    private void NavHistory_Click(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.RefreshBackupsIfIdleAsync();
        SwitchView(HistoryViewControl, NavHistoryBtn, HistoryViewControl.FocusHeading);
    }

    private void NavAdvanced_Click(object sender, RoutedEventArgs e) =>
        SwitchView(AdvancedViewControl, NavAdvancedBtn, AdvancedViewControl.FocusHeading);

    private void NavigateToBuildProfile()
    {
        AdvancedViewControl.SelectBuildProfileTab();
        SwitchView(AdvancedViewControl, NavAdvancedBtn, AdvancedViewControl.FocusHeading);
    }

    private void NavigateToHistory()
    {
        _ = ViewModel.RefreshBackupsIfIdleAsync();
        SwitchView(HistoryViewControl, NavHistoryBtn, HistoryViewControl.FocusHeading);
    }
}
