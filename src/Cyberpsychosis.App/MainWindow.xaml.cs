using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.App.ViewModels;

namespace Cyberpsychosis.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ApplicationHost _host;
    private readonly DispatcherTimer _glitchTimer;
    private readonly Random _rng = new();
    private bool _forceClose;
    private bool _trayHintShown;

    public MainWindow(MainViewModel vm, ApplicationHost host)
    {
        InitializeComponent();
        _vm = vm;
        _host = host;
        DataContext = vm;
        vm.SessionChanged += UpdateStatusVisuals;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentPage)) { PageScroller.ScrollToTop(); AnimatePageIn(); }
            if (e.PropertyName == nameof(MainViewModel.SaveFailed))
                SavedText.Foreground = (Brush)FindResource(_vm.SaveFailed ? "B.Amber" : "B.Success");
        };
        SizeChanged += (_, _) => UpdateCompactRail();
        IsVisibleChanged += (_, _) => vm.Effects.SetWindowVisible(IsVisible && WindowState != WindowState.Minimized);
        StateChanged += (_, _) =>
        {
            vm.Effects.SetWindowVisible(IsVisible && WindowState != WindowState.Minimized);
            MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
            // Compensate for the off-screen resize border when maximised with WindowChrome.
            Frame.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };
        // Occasional, brief logo glitch. Disabled in reduced-motion mode.
        _glitchTimer = new DispatcherTimer(TimeSpan.FromSeconds(6), DispatcherPriority.Background, (_, _) => Glitch(), Dispatcher);
        _glitchTimer.Start();
        UpdateStatusVisuals();
    }

    /// <summary>A quick fade and 6 px rise when a page opens (150 ms). Reduced motion: no animation at all.</summary>
    private void AnimatePageIn()
    {
        if (_vm.ReducedMotion) { PageScroller.BeginAnimation(OpacityProperty, null); PageScroller.Opacity = 1; PageShift.BeginAnimation(TranslateTransform.YProperty, null); return; }
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        PageScroller.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        PageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
    }

    /// <summary>Short windows (or large text scaling): drop the mode caption and shrink START/STOP so the six sections stay visible.</summary>
    private void UpdateCompactRail()
    {
        var compact = ActualHeight < 760;
        ModeCaption.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        RailEngage.Height = compact ? 46 : 60;
    }

    private void UpdateStatusVisuals()
    {
        var active = _vm.IsActive;
        var paused = _vm.IsPaused;
        StatusDot.Fill = (Brush)FindResource(!active ? "B.TextFaint" : paused ? "B.Amber" : "B.Crimson");
        StatusPill.BorderBrush = (Brush)FindResource(!active ? "B.LineBright" : paused ? "B.Amber" : "B.CrimsonDim");
        if (active && !paused)
        {
            var pulse = new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            if (!_vm.ReducedMotion) StatusDot.BeginAnimation(OpacityProperty, pulse);
        }
        else
        {
            StatusDot.BeginAnimation(OpacityProperty, null);
            StatusDot.Opacity = 1;
        }
    }

    private void Glitch()
    {
        _glitchTimer.Interval = TimeSpan.FromSeconds(4 + _rng.NextDouble() * 8);
        if (_vm.ReducedMotion || !IsVisible || WindowState == WindowState.Minimized) return;
        var dx = 2 + _rng.NextDouble() * 3;
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(220) };
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(dx, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0))));
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(-dx * 0.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(dx * 0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220))));
        RedShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, anim);
        var anim2 = anim.Clone();
        foreach (DiscreteDoubleKeyFrame k in anim2.KeyFrames) k.Value = -k.Value;
        CyanShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, anim2);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose)
        {
            e.Cancel = true;
            if (_host.Settings.Global.General.CloseToTray)
            {
                Hide();
                if (!_trayHintShown) { _trayHintShown = true; ((App)Application.Current).NotifyMinimizedToTray(); }
            }
            else
            {
                ((App)Application.Current).ExitApplication();
            }
            return;
        }
        _glitchTimer.Stop();
        base.OnClosing(e);
    }
}
