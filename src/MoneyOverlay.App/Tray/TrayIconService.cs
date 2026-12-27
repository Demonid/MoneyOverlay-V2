using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using H.NotifyIcon;

namespace MoneyOverlay.App.Tray;

/// <summary>
/// Pure WPF system tray icon powered by H.NotifyIcon.Wpf with a dark Fluent context menu.
/// Zero WinForms / System.Drawing dependencies.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly Action<string, Exception?>? _logError;
    private TaskbarIcon? _taskbarIcon;
    private MenuItem? _silenceItem;
    private Separator? _silenceSeparator;
    private MenuItem? _lockItem;
    private MenuItem? _sleepItem;
    private MenuItem? _visibilityItem;
    private bool _disposed;

    public TrayIconService(Action<string, Exception?>? logError = null)
    {
        _logError = logError;
    }

    public event EventHandler? OpenDashboardRequested;
    public event EventHandler? ConfigureAlarmsRequested;
    public event EventHandler? SilenceAlarmRequested;
    public event EventHandler? ToggleLockRequested;
    public event EventHandler? ToggleSleepRequested;
    public event EventHandler? ToggleVisibilityRequested;
    public event EventHandler? RefreshNowRequested;
    public event EventHandler? ExitRequested;

    public void Initialize()
    {
        if (_taskbarIcon is not null || _disposed)
        {
            return;
        }

        _taskbarIcon = new TaskbarIcon
        {
            ToolTipText = "Money Overlay V2",
            MenuActivation = H.NotifyIcon.Core.PopupActivationMode.RightClick,
            ContextMenu = BuildContextMenu()
        };

        try
        {
            var iconUri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            _taskbarIcon.IconSource = BitmapFrame.Create(iconUri);
        }
        catch (Exception ex)
        {
            _logError?.Invoke("Failed to load tray IconSource from pack://application:,,,/Assets/app.ico.", ex);
        }

        _taskbarIcon.TrayMouseDoubleClick += OnTrayDoubleClick;
        _taskbarIcon.ForceCreate(enablesEfficiencyMode: false);
    }

    public void UpdateState(
        bool isRinging,
        bool isLocked,
        bool isSleepMode,
        bool isHidden,
        string? statusTooltip = null)
    {
        if (_disposed || _taskbarIcon is null)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => UpdateState(isRinging, isLocked, isSleepMode, isHidden, statusTooltip));
            return;
        }

        if (_silenceItem is not null)
        {
            _silenceItem.Visibility = isRinging ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_silenceSeparator is not null)
        {
            _silenceSeparator.Visibility = isRinging ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_lockItem is not null)
        {
            _lockItem.Header = isLocked
                ? "Mover / Desbloquear HUD (Ctrl+Alt+M)"
                : "Bloquear HUD (Ctrl+Alt+M)";
        }

        if (_sleepItem is not null)
        {
            _sleepItem.Header = isSleepMode
                ? "Salir de Modo Descanso (Ctrl+Alt+D)"
                : "Modo Descanso (Ctrl+Alt+D)";
        }

        if (_visibilityItem is not null)
        {
            _visibilityItem.Header = isHidden
                ? "Mostrar HUD"
                : "Ocultar HUD";
        }

        string tooltip = string.IsNullOrWhiteSpace(statusTooltip)
            ? "Money Overlay V2"
            : $"Money Overlay V2 — {statusTooltip}";
        // Windows tray tooltips are capped at 127 characters.
        _taskbarIcon.ToolTipText = tooltip.Length > 125 ? tooltip[..125] : tooltip;
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu
        {
            Background = CreateFrozenBrush("#F20F172A"),
            BorderBrush = CreateFrozenBrush("#33FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            HasDropShadow = true
        };

        menu.Template = BuildMenuTemplate();
        var itemStyle = BuildMenuItemStyle();

        _silenceItem = CreateMenuItem("🔇  Apagar Alarma (Ctrl+Alt+S)", itemStyle, (_, _) => SilenceAlarmRequested?.Invoke(this, EventArgs.Empty));
        _silenceItem.Foreground = CreateFrozenBrush("#FCA5A5");
        _silenceItem.FontWeight = FontWeights.Bold;
        _silenceItem.Visibility = Visibility.Collapsed;

        _silenceSeparator = BuildSeparator();
        _silenceSeparator.Visibility = Visibility.Collapsed;

        var openDashboard = CreateMenuItem("⚡  Abrir Panel de Control", itemStyle, (_, _) => OpenDashboardRequested?.Invoke(this, EventArgs.Empty));
        openDashboard.FontWeight = FontWeights.SemiBold;

        var configureAlarms = CreateMenuItem("🔔  Configurar Alarmas y Radar", itemStyle, (_, _) => ConfigureAlarmsRequested?.Invoke(this, EventArgs.Empty));

        _lockItem = CreateMenuItem("Mover / Desbloquear HUD (Ctrl+Alt+M)", itemStyle, (_, _) => ToggleLockRequested?.Invoke(this, EventArgs.Empty));
        _sleepItem = CreateMenuItem("Modo Descanso (Ctrl+Alt+D)", itemStyle, (_, _) => ToggleSleepRequested?.Invoke(this, EventArgs.Empty));
        _visibilityItem = CreateMenuItem("Ocultar HUD", itemStyle, (_, _) => ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty));

        var refreshNow = CreateMenuItem("↻  Actualizar Precios Ahora", itemStyle, (_, _) => RefreshNowRequested?.Invoke(this, EventArgs.Empty));
        var exitItem = CreateMenuItem("Salir", itemStyle, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        menu.Items.Add(_silenceItem);
        menu.Items.Add(_silenceSeparator);
        menu.Items.Add(openDashboard);
        menu.Items.Add(configureAlarms);
        menu.Items.Add(BuildSeparator());
        menu.Items.Add(_lockItem);
        menu.Items.Add(_sleepItem);
        menu.Items.Add(_visibilityItem);
        menu.Items.Add(BuildSeparator());
        menu.Items.Add(refreshNow);
        menu.Items.Add(BuildSeparator());
        menu.Items.Add(exitItem);

        return menu;
    }

    private static MenuItem CreateMenuItem(string header, Style style, RoutedEventHandler onClick)
    {
        var item = new MenuItem
        {
            Header = header,
            Style = style
        };
        item.Click += onClick;
        return item;
    }

    private static Separator BuildSeparator()
    {
        var separator = new Separator
        {
            Margin = new Thickness(8, 4, 8, 4),
            Background = CreateFrozenBrush("#1FFFFFFF"),
            Height = 1
        };
        return separator;
    }

    private static ControlTemplate BuildMenuTemplate()
    {
        var template = new ControlTemplate(typeof(ContextMenu));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.PaddingProperty, new Thickness(4));

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(Panel.IsItemsHostProperty, true);
        border.AppendChild(stack);

        template.VisualTree = border;
        return template;
    }

    private static Style BuildMenuItemStyle()
    {
        var style = new Style(typeof(MenuItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty, CreateFrozenBrush("#E2E8F0")));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI Variable Text, Segoe UI")));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 7, 16, 7)));

        var template = new ControlTemplate(typeof(MenuItem));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "ItemBorder";
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;

        var hoverTrigger = new Trigger
        {
            Property = MenuItem.IsHighlightedProperty,
            Value = true
        };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, CreateFrozenBrush("#29FFFFFF"), "ItemBorder"));
        hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        template.Triggers.Add(hoverTrigger);

        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void OnTrayDoubleClick(object? sender, RoutedEventArgs e)
    {
        OpenDashboardRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_taskbarIcon is not null)
        {
            _taskbarIcon.TrayMouseDoubleClick -= OnTrayDoubleClick;
            _taskbarIcon.Dispose();
            _taskbarIcon = null;
        }
    }
}
