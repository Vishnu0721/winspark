using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WinSpark.App;

public partial class MainWindow : Window
{
    private const double RailCollapsedWidth = 14;
    private const double RailExpandedWidth = 268;
    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(280);
    private static readonly Duration RailAnimDuration = new(TimeSpan.FromMilliseconds(160));

    private readonly DispatcherTimer _closeTimer;
    private bool _railExpanded;

    public MainWindow()
    {
        InitializeComponent();

        _closeTimer = new DispatcherTimer { Interval = CloseDelay };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (!ActiveWindowsRail.IsMouseOver)
                CollapseActiveWindowsRail();
        };
    }

    private void ActiveWindowsRail_OnMouseEnter(object sender, MouseEventArgs e)
    {
        _closeTimer.Stop();
        ExpandActiveWindowsRail();
    }

    private void ActiveWindowsRail_OnMouseLeave(object sender, MouseEventArgs e)
    {
        // Delay close so moving onto list items / scrollbar does not flap the rail.
        _closeTimer.Stop();
        _closeTimer.Start();
    }

    private void ExpandActiveWindowsRail()
    {
        if (_railExpanded)
            return;

        _railExpanded = true;
        ActiveWindowsCollapsedCue.Visibility = Visibility.Collapsed;
        ActiveWindowsPanelContent.Opacity = 1;
        ActiveWindowsPanelContent.IsHitTestVisible = true;
        AnimateRailWidth(RailExpandedWidth);
    }

    private void CollapseActiveWindowsRail()
    {
        if (!_railExpanded)
            return;

        _railExpanded = false;
        ActiveWindowsPanelContent.IsHitTestVisible = false;
        ActiveWindowsPanelContent.Opacity = 0;
        ActiveWindowsCollapsedCue.Visibility = Visibility.Visible;
        AnimateRailWidth(RailCollapsedWidth);
    }

    private void AnimateRailWidth(double toWidth)
    {
        var animation = new DoubleAnimation
        {
            To = toWidth,
            Duration = RailAnimDuration,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        ActiveWindowsRail.BeginAnimation(FrameworkElement.WidthProperty, animation);
    }
}
