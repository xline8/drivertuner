using System.Windows.Controls;

namespace DriverTuner.App.Views;

public partial class AdvancedView : UserControl
{
    public AdvancedView() => InitializeComponent();

    public void FocusHeading() => HeadingText.Focus();
    public void SelectBuildProfileTab() => Tabs.SelectedIndex = 0;
}
