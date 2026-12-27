using System.Windows;
using System.Windows.Input;
using MoneyOverlay.App.Interop;
using MoneyOverlay.App.Services;
using MoneyOverlay.App.ViewModels;

namespace MoneyOverlay.App.Views;

public partial class DashboardWindow : Window
{
    private readonly DashboardViewModel _viewModel;
    private bool _allowClose;

    public DashboardWindow(AppController controller)
    {
        InitializeComponent();
        _viewModel = new DashboardViewModel(controller);
        DataContext = _viewModel;

        _viewModel.ResetDefaultsConfirmationRequested += OnResetDefaultsRequested;
        _viewModel.HotkeyCaptureRequested += OnHotkeyCaptureRequested;
    }

    public DashboardViewModel ViewModel => _viewModel;

    public void SelectTab(int index)
    {
        _viewModel.SelectedTabIndex = Math.Clamp(index, 0, 4);
    }

    public void RefreshAllData()
    {
        _viewModel.RefreshAllData();
    }

    public void ForceClose()
    {
        _allowClose = true;
        _viewModel.ResetDefaultsConfirmationRequested -= OnResetDefaultsRequested;
        _viewModel.HotkeyCaptureRequested -= OnHotkeyCaptureRequested;
        _viewModel.Cleanup();
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32OverlayInterop.ApplyStandardWindowChrome(
            this,
            darkMode: true,
            cornerPreference: Win32OverlayInterop.DwmWindowCornerPreference.Round,
            backdropType: Win32OverlayInterop.DwmSystemBackdropType.MainWindow);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _viewModel.CancelHotkeyCapture();
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void OnResetDefaultsRequested(object? sender, EventArgs e)
    {
        ResetConfirmOverlay.Visibility = Visibility.Visible;
    }

    private void CancelReset_Click(object sender, RoutedEventArgs e)
    {
        ResetConfirmOverlay.Visibility = Visibility.Collapsed;
    }

    private void ConfirmReset_Click(object sender, RoutedEventArgs e)
    {
        ResetConfirmOverlay.Visibility = Visibility.Collapsed;
        _viewModel.ConfirmResetDefaults();
    }

    private void OnHotkeyCaptureRequested(object? sender, EventArgs e)
    {
        Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_viewModel.IsCapturingHotkey)
        {
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            _viewModel.CancelHotkeyCapture();
            e.Handled = true;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        uint mods = 0;
        var currentMods = Keyboard.Modifiers;
        if ((currentMods & ModifierKeys.Control) != 0) mods |= GlobalHotkeyManager.MOD_CONTROL;
        if ((currentMods & ModifierKeys.Alt) != 0) mods |= GlobalHotkeyManager.MOD_ALT;
        if ((currentMods & ModifierKeys.Shift) != 0) mods |= GlobalHotkeyManager.MOD_SHIFT;
        if ((currentMods & ModifierKeys.Windows) != 0) mods |= GlobalHotkeyManager.MOD_WIN;

        if (mods == 0)
        {
            e.Handled = true;
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            e.Handled = true;
            return;
        }

        string display = GlobalHotkeyManager.FormatHotkey(mods, vk);
        _viewModel.ApplyCapturedHotkey(mods, vk, display);
        e.Handled = true;
    }
}
