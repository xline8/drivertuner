using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using DriverTuner.Core.Applier;
using Wpf.Ui.Controls;

namespace DriverTuner.App.Dialogs;

public partial class WatchdogDialog : FluentWindow
{
    private readonly WatchdogSession _session;
    public bool ChangesKept { get; private set; }
    public string OutcomeMessage { get; private set; } = string.Empty;

    public WatchdogDialog(WatchdogSession session, IReadOnlyList<string> rebootTriggerKeys)
    {
        InitializeComponent();
        _session = session;
        CountdownProgress.Maximum = session.TimeoutSeconds;
        CountdownProgress.Value = session.TimeoutSeconds;
        CountdownText.Text = FormatSeconds(session.TimeoutSeconds);

        if (rebootTriggerKeys.Count > 0)
        {
            RebootNoticeBorder.Visibility = Visibility.Visible;
            RebootNoticeText.Text =
                $"Reboot recommended for system/service keys: {string.Join(", ", rebootTriggerKeys)}. " +
                "You can keep changes now and reboot when ready.";
        }

        Loaded += async (_, _) =>
        {
            // Fail-safe keyboard focus: if the screen is blank and the user hits Enter/Space, revert rather than confirming broken display settings.
            RevertButton.Focus();
            AnnounceMilestone(session.TimeoutSeconds);

            var progress = new Progress<int>(remaining =>
            {
                CountdownText.Text = FormatSeconds(remaining);
                CountdownProgress.Value = remaining;
                if (remaining is 10 or 5)
                    AnnounceMilestone(remaining);
            });

            _ = _session.StartCountdownAsync(progress);
            var (kept, message) = await _session.Completion;
            ChangesKept = kept;
            OutcomeMessage = message;
            if (IsLoaded)
            {
                DialogResult = kept;
                Close();
            }
        };
    }

    private void AnnounceMilestone(int seconds)
    {
        CountdownAnnouncer.Text = $"{FormatSeconds(seconds)} remaining before automatic revert.";
        UIElementAutomationPeer.FromElement(CountdownAnnouncer)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static string FormatSeconds(int seconds) =>
        $"{seconds} {(seconds == 1 ? "second" : "seconds")}";

    protected override void OnClosing(CancelEventArgs e)
    {
        // Fail-safe: closing via Alt+F4 before confirmation triggers immediate revert rather than stranding unconfirmed display changes
        if (!_session.IsSettled)
        {
            e.Cancel = true;
            KeepButton.IsEnabled = false;
            RevertButton.IsEnabled = false;
            CountdownText.Text = "Reverting…";
            _ = _session.RevertNowAsync();
            return;
        }
        base.OnClosing(e);
    }

    private void KeepButton_Click(object sender, RoutedEventArgs e)
    {
        KeepButton.IsEnabled = false;
        RevertButton.IsEnabled = false;
        _session.ConfirmKeepChanges();
    }

    private async void RevertButton_Click(object sender, RoutedEventArgs e)
    {
        KeepButton.IsEnabled = false;
        RevertButton.IsEnabled = false;
        CountdownText.Text = "Reverting…";
        await _session.RevertNowAsync();
    }
}
