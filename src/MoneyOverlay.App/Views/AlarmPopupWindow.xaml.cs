using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MoneyOverlay.App.Views;

public sealed class AlarmPopupItem
{
    public required string Title { get; init; }
    public required string Message { get; init; }
    public required string BadgeText { get; init; }
    public required string TimestampText { get; init; }
    public required Brush AccentBrush { get; init; }
    public Visibility BadgeVisibility => string.IsNullOrWhiteSpace(BadgeText) ? Visibility.Collapsed : Visibility.Visible;
}

public partial class AlarmPopupWindow : Window
{
    private const int MaxVisibleAlerts = 25;
    private readonly ObservableCollection<AlarmPopupItem> _items = [];
    private Storyboard? _pulseStoryboard;
    private bool _allowClose;

    public AlarmPopupWindow()
    {
        InitializeComponent();
        AlertsItemsControl.ItemsSource = _items;
        BuildPulseAnimation();
    }

    public event EventHandler? SilenceRequested;
    public event EventHandler? OpenAlarmsRequested;

    public int AlertCount => _items.Count;

    public void AddAlert(string title, string message, string badgeText = "", string accentHex = "#EF4444")
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => AddAlert(title, message, badgeText, accentHex));
            return;
        }

        string timestamp = DateTime.Now.ToString("HH:mm:ss");
        var item = new AlarmPopupItem
        {
            Title = title,
            Message = message,
            BadgeText = badgeText,
            TimestampText = timestamp,
            AccentBrush = CreateFrozenBrush(accentHex, Color.FromRgb(0xEF, 0x44, 0x44))
        };

        _items.Insert(0, item);
        while (_items.Count > MaxVisibleAlerts)
        {
            _items.RemoveAt(_items.Count - 1);
        }

        CountBadgeText.Text = _items.Count == 1 ? "1 alerta" : $"{_items.Count} alertas";
        HeaderTimestampText.Text = $"Última: {timestamp}";

        PositionBottomRight();
        if (!IsVisible)
        {
            Show();
        }

        Topmost = true;
        StartPulse();
    }

    public void ClearAndHide()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ClearAndHide);
            return;
        }

        StopPulse();
        _items.Clear();
        CountBadgeText.Text = "0 alertas";
        Hide();
    }

    public void ForceClose()
    {
        _allowClose = true;
        StopPulse();
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            SilenceRequested?.Invoke(this, EventArgs.Empty);
            ClearAndHide();
            return;
        }

        StopPulse();
        base.OnClosing(e);
    }

    private void PositionBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        UpdateLayout();
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : 280;

        Left = workArea.Right - width - 16;
        Top = workArea.Bottom - height - 16;
    }

    private void BuildPulseAnimation()
    {
        var colorAnim = new ColorAnimation
        {
            From = Color.FromRgb(0xEF, 0x44, 0x44),
            To = Color.FromRgb(0xF5, 0x9E, 0x0B),
            Duration = TimeSpan.FromMilliseconds(750),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(colorAnim, PulseBrush);
        Storyboard.SetTargetProperty(colorAnim, new PropertyPath(SolidColorBrush.ColorProperty));

        var glowAnim = new DoubleAnimation
        {
            From = 0.35,
            To = 0.85,
            Duration = TimeSpan.FromMilliseconds(750),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(glowAnim, PulseShadow);
        Storyboard.SetTargetProperty(glowAnim, new PropertyPath(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty));

        _pulseStoryboard = new Storyboard();
        _pulseStoryboard.Children.Add(colorAnim);
        _pulseStoryboard.Children.Add(glowAnim);
    }

    private void StartPulse()
    {
        _pulseStoryboard?.Begin(this, true);
    }

    private void StopPulse()
    {
        _pulseStoryboard?.Stop(this);
    }

    private static Brush CreateFrozenBrush(string hex, Color fallback)
    {
        try
        {
            var converted = ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(converted is Color c ? c : fallback);
            brush.Freeze();
            return brush;
        }
        catch (FormatException ex)
        {
            System.Diagnostics.Trace.TraceWarning($"AlarmPopupWindow: invalid accent hex '{hex}', using fallback. {ex.Message}");
            var brush = new SolidColorBrush(fallback);
            brush.Freeze();
            return brush;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void SilenceButton_Click(object sender, RoutedEventArgs e)
    {
        SilenceRequested?.Invoke(this, EventArgs.Empty);
        ClearAndHide();
    }

    private void OpenAlarmsButton_Click(object sender, RoutedEventArgs e)
    {
        OpenAlarmsRequested?.Invoke(this, EventArgs.Empty);
    }
}
