using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MoneyOverlay.App.Interop;
using MoneyOverlay.App.Themes;
using MoneyOverlay.App.ViewModels;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;

namespace MoneyOverlay.App.Views;

/// <summary>
/// Attached behavior driving crisp emerald/rose flash pulses on a tile overlay border
/// whenever <see cref="AssetTileViewModel.FlashTrigger"/> increments.
/// </summary>
public static class TileFlashBehavior
{
    private static readonly SolidColorBrush UpFlashBrush = CreateFrozenBrush(Color.FromArgb(0x52, 0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush DownFlashBrush = CreateFrozenBrush(Color.FromArgb(0x52, 0xF4, 0x3F, 0x5E));

    public static readonly DependencyProperty FlashTriggerProperty =
        DependencyProperty.RegisterAttached(
            "FlashTrigger",
            typeof(int),
            typeof(TileFlashBehavior),
            new PropertyMetadata(0, OnFlashTriggerChanged));

    public static readonly DependencyProperty DirectionProperty =
        DependencyProperty.RegisterAttached(
            "Direction",
            typeof(PriceDirection),
            typeof(TileFlashBehavior),
            new PropertyMetadata(PriceDirection.None));

    public static int GetFlashTrigger(DependencyObject obj) => (int)obj.GetValue(FlashTriggerProperty);
    public static void SetFlashTrigger(DependencyObject obj, int value) => obj.SetValue(FlashTriggerProperty, value);

    public static PriceDirection GetDirection(DependencyObject obj) => (PriceDirection)obj.GetValue(DirectionProperty);
    public static void SetDirection(DependencyObject obj, PriceDirection value) => obj.SetValue(DirectionProperty, value);

    private static void OnFlashTriggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border) return;
        if ((int)e.NewValue <= 0 || (int)e.NewValue == (int)e.OldValue) return;

        PriceDirection dir = GetDirection(border);
        if (dir == PriceDirection.None) return;

        border.Background = dir == PriceDirection.Up ? UpFlashBrush : DownFlashBrush;

        var anim = new DoubleAnimation
        {
            From = 0.9,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(460),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        border.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Frameless, layered, click-through topmost HUD overlay with Dynamic Pill hover expansion,
/// multi-monitor DPI-aware anchoring, drag/scroll editing when unlocked, and smart timer lifecycle.
/// </summary>
public partial class OverlayWindow : Window, IDisposable
{
    private const double AnchorPaddingDip = 14.0;
    private const double HoverApproachMarginDip = 8.0;
    private const double EdgePeekThresholdDip = 24.0;
    private const double EdgePeekIdleOpacity = 0.08;
    private const int ProximityIntervalMs = 75;
    private const int PillCollapseDebounceMs = 350;

    private readonly DispatcherTimer _proximityTimer;
    private readonly GlobalHotkeyManager _hotkeyManager = new();

    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private OverlayConfig _currentConfig = OverlayConfig.CreateDefault();
    private DateTime? _cursorLeftPillUtc;
    private double _currentAnimatedOpacity = -1.0;
    private bool _isDragging;
    private bool _isRepositioning;
    private bool _disposed;

    public OverlayViewModel ViewModel { get; }
    public GlobalHotkeyManager HotkeyManager => _hotkeyManager;
    public IReadOnlyList<string> HotkeyWarnings => _hotkeyManager.RegistrationWarnings;

    /// <summary>
    /// Raised when the user finishes dragging or scroll-scaling while unlocked.
    /// Parameters: (customX, customY, monitorDeviceName, scale).
    /// </summary>
    public event Action<double?, double?, string?, double>? PositionOrScaleChanged;

    /// <summary>
    /// Raised when one of the registered global hotkeys fires.
    /// </summary>
    public event Action<OverlayHotkeyAction>? HotkeyPressed;

    public event Action<bool>? LockStateChanged;
    public event Action<bool>? SleepStateChanged;
    public event Action<bool>? VisibilityStateChanged;

    public OverlayWindow() : this(new OverlayViewModel())
    {
    }

    public OverlayWindow(OverlayViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = ViewModel;

        ThemeManager.EnsureBaseStylesLoaded();
        InitializeComponent();

        _proximityTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(ProximityIntervalMs)
        };
        _proximityTimer.Tick += OnProximityTick;

        _hotkeyManager.HotkeyPressed += OnHotkeyManagerPressed;

        SizeChanged += OnOverlaySizeChanged;
        MouseLeftButtonDown += OnOverlayMouseLeftButtonDown;
        MouseWheel += OnOverlayMouseWheel;
        Loaded += OnOverlayLoaded;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        Win32OverlayInterop.ApplyOverlayExtendedStyles(_hwnd, clickThrough: ViewModel.IsLocked);

        _hotkeyManager.RegisterAll(
            _hwnd,
            _currentConfig.HideHotkeyModifiers,
            _currentConfig.HideHotkeyVk,
            _currentConfig.HideHotkeyDisplay);
    }

    private void OnOverlayLoaded(object sender, RoutedEventArgs e)
    {
        AnimateOpacityTo(ViewModel.Opacity, durationMs: 120);
        RepositionWindow(_currentConfig);
        UpdateProximityTimerState();
    }

    protected override void OnClosed(EventArgs e)
    {
        Dispose();
        base.OnClosed(e);
    }

    public void ApplyConfig(OverlayConfig config, bool reposition = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        _currentConfig = config;

        ThemeManager.ApplyTheme(config.Theme);
        ViewModel.ApplyConfig(config);

        if (_hwnd != IntPtr.Zero)
        {
            Win32OverlayInterop.ApplyOverlayExtendedStyles(_hwnd, clickThrough: ViewModel.IsLocked);
        }

        if (!ViewModel.AutoPeekOnEdgeHover)
        {
            AnimateOpacityTo(ViewModel.Opacity, durationMs: 140);
        }

        UpdateProximityTimerState();

        if (reposition && IsLoaded)
        {
            Dispatcher.BeginInvoke(() => RepositionWindow(_currentConfig), DispatcherPriority.Loaded);
        }
    }

    public void UpdateQuotes(IEnumerable<AssetQuote> quotes) =>
        ViewModel.UpdateQuotes(quotes);

    public void SetConnectionState(bool wsConnected, string? statusTooltip = null, DateTime? lastSyncUtc = null) =>
        ViewModel.SetConnectionState(wsConnected, statusTooltip, lastSyncUtc);

    public void ToggleLockMode() => SetLocked(!ViewModel.IsLocked);

    public void SetLocked(bool locked)
    {
        if (ViewModel.IsLocked == locked) return;

        ViewModel.IsLocked = locked;
        _cursorLeftPillUtc = null;

        if (_hwnd != IntPtr.Zero)
        {
            Win32OverlayInterop.ApplyOverlayExtendedStyles(_hwnd, clickThrough: locked);
        }

        if (!locked)
        {
            if (ViewModel.LayoutMode == OverlayLayoutMode.DynamicPill)
                ViewModel.SetExpanded(true);
            AnimateOpacityTo(Math.Max(0.85, ViewModel.Opacity), durationMs: 120);
        }
        else
        {
            if (ViewModel.LayoutMode == OverlayLayoutMode.DynamicPill && ViewModel.PillExpandOnHover)
                ViewModel.SetExpanded(false);
            AnimateOpacityTo(ViewModel.Opacity, durationMs: 140);
        }

        UpdateProximityTimerState();
        LockStateChanged?.Invoke(locked);
    }

    public void ToggleSleepMode() => SetSleepMode(!ViewModel.IsSleepMode);

    public void SetSleepMode(bool sleep)
    {
        if (ViewModel.IsSleepMode == sleep) return;

        ViewModel.IsSleepMode = sleep;
        _cursorLeftPillUtc = null;

        if (sleep)
        {
            ViewModel.RefreshSleepTiles();
            AnimateOpacityTo(Math.Max(0.92, ViewModel.Opacity), durationMs: 160);
        }
        else
        {
            AnimateOpacityTo(ViewModel.Opacity, durationMs: 160);
        }

        UpdateProximityTimerState();
        Dispatcher.BeginInvoke(() => RepositionWindow(_currentConfig), DispatcherPriority.Loaded);
        SleepStateChanged?.Invoke(sleep);
    }

    public void ToggleVisibility() => SetOverlayVisible(ViewModel.IsOverlayHidden);

    public void SetOverlayVisible(bool visible)
    {
        bool hidden = !visible;
        if (ViewModel.IsOverlayHidden == hidden && (visible ? IsVisible : !IsVisible))
            return;

        ViewModel.IsOverlayHidden = hidden;

        if (visible)
        {
            Show();
            Win32OverlayInterop.EnsureTopMost(_hwnd);
            AnimateOpacityTo(ViewModel.Opacity, durationMs: 140);
        }
        else
        {
            Hide();
        }

        UpdateProximityTimerState();
        VisibilityStateChanged?.Invoke(visible);
    }

    public void UpdateHideHotkey(uint modifiers, uint vk, string? display)
    {
        _currentConfig.HideHotkeyModifiers = modifiers;
        _currentConfig.HideHotkeyVk = vk;
        _currentConfig.HideHotkeyDisplay = string.IsNullOrWhiteSpace(display)
            ? GlobalHotkeyManager.FormatHotkey(modifiers, vk)
            : display;

        ViewModel.HideHotkeyDisplay = _currentConfig.HideHotkeyDisplay;

        if (_hwnd != IntPtr.Zero)
        {
            _hotkeyManager.UpdateHideHotkey(modifiers, vk, _currentConfig.HideHotkeyDisplay);
        }
    }

    public void EnsureTopMost() => Win32OverlayInterop.EnsureTopMost(_hwnd);

    public void RepositionWindow(OverlayConfig? config = null)
    {
        if (_isRepositioning || _isDragging) return;

        var cfg = config ?? _currentConfig;
        _isRepositioning = true;

        try
        {
            UpdateLayout();

            double widthDip = ActualWidth > 1 ? ActualWidth : DesiredSize.Width;
            double heightDip = ActualHeight > 1 ? ActualHeight : DesiredSize.Height;
            if (widthDip < 10) widthDip = 200;
            if (heightDip < 10) heightDip = 48;

            Matrix fromDevice = MonitorHelper.GetTransformFromDevice(this);

            if (ViewModel.IsSleepMode)
            {
                MonitorBounds activeMonitor = !string.IsNullOrWhiteSpace(cfg.MonitorDeviceName)
                    ? MonitorHelper.GetMonitorByDeviceName(cfg.MonitorDeviceName)
                    : MonitorHelper.GetMonitorForWindow(this);

                Point sleepPos = MonitorHelper.ComputeAnchorPosition(
                    "MiddleCenter", widthDip, heightDip, activeMonitor, 0, fromDevice);
                Left = sleepPos.X;
                Top = sleepPos.Y;
                return;
            }

            if (cfg.CustomX.HasValue && cfg.CustomY.HasValue)
            {
                Point clamped = MonitorHelper.EnsureVisibleOnVirtualScreen(
                    cfg.CustomX.Value, cfg.CustomY.Value, widthDip, heightDip, fromDevice);
                Left = clamped.X;
                Top = clamped.Y;
                return;
            }

            MonitorBounds monitor = MonitorHelper.GetMonitorByDeviceName(cfg.MonitorDeviceName);
            Point anchor = MonitorHelper.ComputeAnchorPosition(
                cfg.PositionPreset, widthDip, heightDip, monitor, AnchorPaddingDip, fromDevice);

            Left = anchor.X;
            Top = anchor.Y;
        }
        finally
        {
            _isRepositioning = false;
        }
    }

    /// <summary>
    /// Smart timer lifecycle: 75ms proximity timer runs ONLY when hover-driven behaviors are active
    /// and the overlay is visible, unlocked-check passes, and not in Sleep Mode.
    /// </summary>
    private void UpdateProximityTimerState()
    {
        bool needsProximity =
            !_disposed &&
            !ViewModel.IsOverlayHidden &&
            !ViewModel.IsSleepMode &&
            ViewModel.IsLocked &&
            ((ViewModel.LayoutMode == OverlayLayoutMode.DynamicPill && ViewModel.PillExpandOnHover) ||
             ViewModel.AutoFadeOnMouseHover ||
             ViewModel.AutoPeekOnEdgeHover);

        if (needsProximity && !_proximityTimer.IsEnabled)
        {
            _proximityTimer.Start();
        }
        else if (!needsProximity && _proximityTimer.IsEnabled)
        {
            _proximityTimer.Stop();
            _cursorLeftPillUtc = null;
        }
    }

    private void OnProximityTick(object? sender, EventArgs e)
    {
        if (_disposed || ViewModel.IsOverlayHidden || ViewModel.IsSleepMode || !ViewModel.IsLocked)
            return;

        if (!Win32OverlayInterop.TryGetCursorPositionPx(out var cursorPx))
            return;

        Matrix fromDevice = MonitorHelper.GetTransformFromDevice(this);
        Point cursorDip = MonitorHelper.PixelsToDip(cursorPx.X, cursorPx.Y, fromDevice);

        Rect winRect = new(Left, Top, Math.Max(ActualWidth, 1), Math.Max(ActualHeight, 1));
        Rect approachRect = winRect;
        approachRect.Inflate(HoverApproachMarginDip, HoverApproachMarginDip);

        bool overWindow = winRect.Contains(cursorDip);
        bool nearWindow = approachRect.Contains(cursorDip);

        // 1. Dynamic Pill hover expansion with 350ms collapse debounce
        bool isDynamicPillHover = ViewModel.LayoutMode == OverlayLayoutMode.DynamicPill && ViewModel.PillExpandOnHover;
        if (isDynamicPillHover)
        {
            if (nearWindow)
            {
                _cursorLeftPillUtc = null;
                if (!ViewModel.IsExpanded)
                {
                    ViewModel.SetExpanded(true);
                    AnimateOpacityTo(ViewModel.Opacity, durationMs: 120);
                }
            }
            else if (ViewModel.IsExpanded)
            {
                _cursorLeftPillUtc ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - _cursorLeftPillUtc.Value).TotalMilliseconds >= PillCollapseDebounceMs)
                {
                    ViewModel.SetExpanded(false);
                    _cursorLeftPillUtc = null;
                }
            }
        }

        // 2. AutoPeekOnEdgeHover (subtle idle peek until cursor approaches edge or overlay)
        if (ViewModel.AutoPeekOnEdgeHover)
        {
            bool nearEdge = IsCursorNearAnchoredEdge(cursorPx.X, cursorPx.Y, fromDevice);
            double target = (nearEdge || nearWindow) ? ViewModel.Opacity : EdgePeekIdleOpacity;
            AnimateOpacityTo(target, durationMs: 180);
            return;
        }

        // 3. AutoFadeOnMouseHover (fade away on hover when NOT actively inspecting an expanded Dynamic Pill)
        if (ViewModel.AutoFadeOnMouseHover && !isDynamicPillHover)
        {
            double target = overWindow ? ViewModel.HoverFadeOpacity : ViewModel.Opacity;
            AnimateOpacityTo(target, durationMs: 160);
        }
        else if (ViewModel.AutoFadeOnMouseHover && isDynamicPillHover && !overWindow)
        {
            AnimateOpacityTo(ViewModel.Opacity, durationMs: 160);
        }
    }

    private bool IsCursorNearAnchoredEdge(int cursorXPx, int cursorYPx, Matrix fromDevice)
    {
        MonitorBounds monitor = MonitorHelper.GetMonitorByDeviceName(_currentConfig.MonitorDeviceName);
        Point cursorDip = MonitorHelper.PixelsToDip(cursorXPx, cursorYPx, fromDevice);
        Point tl = fromDevice.Transform(new Point(monitor.WorkAreaPx.Left, monitor.WorkAreaPx.Top));
        Point br = fromDevice.Transform(new Point(monitor.WorkAreaPx.Right, monitor.WorkAreaPx.Bottom));

        // Ensure cursor is within this monitor's span first.
        if (cursorDip.X < tl.X - 4 || cursorDip.X > br.X + 4 ||
            cursorDip.Y < tl.Y - 4 || cursorDip.Y > br.Y + 4)
        {
            return false;
        }

        string preset = (_currentConfig.PositionPreset ?? "TopRight").Trim();
        if (preset.Contains("Left", StringComparison.OrdinalIgnoreCase) && cursorDip.X - tl.X <= EdgePeekThresholdDip)
            return true;
        if (preset.Contains("Right", StringComparison.OrdinalIgnoreCase) && br.X - cursorDip.X <= EdgePeekThresholdDip)
            return true;
        if (preset.Contains("Top", StringComparison.OrdinalIgnoreCase) && cursorDip.Y - tl.Y <= EdgePeekThresholdDip)
            return true;
        if (preset.Contains("Bottom", StringComparison.OrdinalIgnoreCase) && br.Y - cursorDip.Y <= EdgePeekThresholdDip)
            return true;

        return false;
    }

    private void AnimateOpacityTo(double targetOpacity, int durationMs)
    {
        double clamped = Math.Clamp(targetOpacity, 0.05, 1.0);
        if (Math.Abs(clamped - _currentAnimatedOpacity) < 0.01)
            return;

        _currentAnimatedOpacity = clamped;
        var anim = new DoubleAnimation
        {
            To = clamped,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, anim);
    }

    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || _isDragging || _isRepositioning) return;

        // Keep anchored edge/corner glued when pill expands/collapses or tile count changes.
        if (ViewModel.IsSleepMode || (!_currentConfig.CustomX.HasValue && !_currentConfig.CustomY.HasValue))
        {
            RepositionWindow(_currentConfig);
        }
        else if (_currentConfig.CustomX.HasValue && _currentConfig.CustomY.HasValue)
        {
            // Keep custom-positioned window visible if it grows near a monitor boundary.
            Matrix fromDevice = MonitorHelper.GetTransformFromDevice(this);
            Point clamped = MonitorHelper.EnsureVisibleOnVirtualScreen(Left, Top, ActualWidth, ActualHeight, fromDevice);
            if (Math.Abs(clamped.X - Left) > 0.5 || Math.Abs(clamped.Y - Top) > 0.5)
            {
                _isRepositioning = true;
                try
                {
                    Left = clamped.X;
                    Top = clamped.Y;
                }
                finally
                {
                    _isRepositioning = false;
                }
            }
        }
    }

    private void OnOverlayMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.IsLocked || e.ChangedButton != MouseButton.Left)
            return;

        _isDragging = true;
        try
        {
            DragMove();

            Matrix fromDevice = MonitorHelper.GetTransformFromDevice(this);
            Point clamped = MonitorHelper.EnsureVisibleOnVirtualScreen(Left, Top, ActualWidth, ActualHeight, fromDevice);
            Left = clamped.X;
            Top = clamped.Y;

            MonitorBounds monitor = MonitorHelper.GetMonitorForWindow(this);
            _currentConfig.CustomX = Math.Round(Left, 1);
            _currentConfig.CustomY = Math.Round(Top, 1);
            _currentConfig.MonitorDeviceName = monitor.DeviceName;

            PositionOrScaleChanged?.Invoke(
                _currentConfig.CustomX,
                _currentConfig.CustomY,
                _currentConfig.MonitorDeviceName,
                ViewModel.Scale);
        }
        catch (InvalidOperationException)
        {
            // Mouse button released before DragMove started — harmless WPF gesture cancellation.
        }
        finally
        {
            _isDragging = false;
        }
    }

    private void OnOverlayMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ViewModel.IsLocked) return;

        double delta = e.Delta > 0 ? 0.05 : -0.05;
        double nextScale = Math.Round(Math.Clamp(ViewModel.Scale + delta, 0.6, 2.2), 2);
        if (Math.Abs(nextScale - ViewModel.Scale) < 0.001) return;

        ViewModel.Scale = nextScale;
        _currentConfig.Scale = nextScale;

        PositionOrScaleChanged?.Invoke(
            _currentConfig.CustomX,
            _currentConfig.CustomY,
            _currentConfig.MonitorDeviceName,
            nextScale);

        e.Handled = true;
    }

    private void OnHotkeyManagerPressed(OverlayHotkeyAction action)
    {
        if (Dispatcher.CheckAccess())
        {
            HotkeyPressed?.Invoke(action);
        }
        else
        {
            Dispatcher.BeginInvoke(() => HotkeyPressed?.Invoke(action));
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_hotkeyManager.HandleWndProcMessage(msg, wParam, ref handled))
            return IntPtr.Zero;

        if (msg is Win32OverlayInterop.WM_DISPLAYCHANGE or Win32OverlayInterop.WM_DPICHANGED)
        {
            Dispatcher.BeginInvoke(() => RepositionWindow(_currentConfig), DispatcherPriority.Background);
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _proximityTimer.Stop();
        _proximityTimer.Tick -= OnProximityTick;

        _hotkeyManager.HotkeyPressed -= OnHotkeyManagerPressed;
        _hotkeyManager.Dispose();

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        SizeChanged -= OnOverlaySizeChanged;
        MouseLeftButtonDown -= OnOverlayMouseLeftButtonDown;
        MouseWheel -= OnOverlayMouseWheel;
        Loaded -= OnOverlayLoaded;

        ViewModel.Dispose();
    }
}
