using System.Windows;
using System.Windows.Controls;

namespace DriverTuner.App.Views;

public partial class HomeView : UserControl
{
    public static readonly DependencyProperty CardColumnsProperty = DependencyProperty.Register(
        nameof(CardColumns),
        typeof(int),
        typeof(HomeView),
        new PropertyMetadata(2));

    public int CardColumns
    {
        get => (int)GetValue(CardColumnsProperty);
        set => SetValue(CardColumnsProperty, value);
    }

    public HomeView() => InitializeComponent();

    public void FocusHeading() => HeadingText.Focus();

    public void SetContentPadding(Thickness padding)
    {
        ContentContainer.Margin = padding;
        StickyBarInner.Margin = new Thickness(padding.Left, 12, padding.Right, 12);
    }

    public void SetCompactLayout(bool compact) => CardColumns = compact ? 1 : 2;
}
