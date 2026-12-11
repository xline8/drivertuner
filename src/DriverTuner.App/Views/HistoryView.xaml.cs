using System.Windows.Controls;

namespace DriverTuner.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    public void FocusHeading() => HeadingText.Focus();
}
