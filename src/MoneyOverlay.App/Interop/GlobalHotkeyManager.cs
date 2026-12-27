using System.Runtime.InteropServices;

namespace MoneyOverlay.App.Interop;

public enum OverlayHotkeyAction
{
    ToggleLockMove = 1,
    ToggleSleepMode = 2,
    ToggleVisibility = 3,
    SilenceAlarm = 4
}

public sealed record HotkeyRegistrationStatus(
    OverlayHotkeyAction Action,
    string DisplayText,
    bool Succeeded,
    int ErrorCode,
    string? WarningMessage);

/// <summary>
/// Registers and tracks global Win32 hotkeys for the overlay without silently swallowing conflicts.
/// Call HandleWndProcMessage from an HwndSource hook to receive hotkey invocations.
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    public const uint VK_M = 0x4D;
    public const uint VK_D = 0x44;
    public const uint VK_H = 0x48;
    public const uint VK_S = 0x53;

    public const uint DefaultHideModifiers = MOD_CONTROL | MOD_ALT;
    public const uint DefaultHideVk = VK_H;
    public const string DefaultHideDisplay = "Ctrl+Alt+H";

    private const int BaseHotkeyId = 0x4D4F; // "MO"

    private readonly List<int> _registeredIds = [];
    private readonly List<HotkeyRegistrationStatus> _statuses = [];
    private readonly List<string> _warnings = [];
    private readonly Dictionary<int, OverlayHotkeyAction> _idToAction = new();
    private IntPtr _hwnd;
    private bool _disposed;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public IReadOnlyList<HotkeyRegistrationStatus> RegistrationStatuses => _statuses;
    public IReadOnlyList<string> RegistrationWarnings => _warnings;
    public bool HasWarnings => _warnings.Count > 0;

    public event Action<OverlayHotkeyAction>? HotkeyPressed;

    /// <summary>
    /// Registers all 4 overlay hotkeys on the provided HWND, un-registering any previous bindings first.
    /// Conflicts are recorded in <see cref="RegistrationWarnings"/> and <see cref="RegistrationStatuses"/>.
    /// </summary>
    public void RegisterAll(
        IntPtr hWnd,
        uint hideModifiers = DefaultHideModifiers,
        uint hideVk = DefaultHideVk,
        string? hideDisplay = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UnregisterAll();
        _hwnd = hWnd;

        if (_hwnd == IntPtr.Zero)
        {
            const string msg = "No se pudieron registrar los atajos globales: identificador de ventana inválido.";
            _warnings.Add(msg);
            return;
        }

        uint effectiveHideMods = hideModifiers == 0 ? DefaultHideModifiers : hideModifiers;
        uint effectiveHideVk = hideVk == 0 ? DefaultHideVk : hideVk;
        string effectiveHideDisplay = string.IsNullOrWhiteSpace(hideDisplay)
            ? FormatHotkey(effectiveHideMods, effectiveHideVk)
            : hideDisplay;

        TryRegister(OverlayHotkeyAction.ToggleLockMove, MOD_CONTROL | MOD_ALT, VK_M, "Ctrl+Alt+M", "Mover/Bloquear HUD");
        TryRegister(OverlayHotkeyAction.ToggleSleepMode, MOD_CONTROL | MOD_ALT, VK_D, "Ctrl+Alt+D", "Modo Sueño");
        TryRegister(OverlayHotkeyAction.ToggleVisibility, effectiveHideMods, effectiveHideVk, effectiveHideDisplay, "Ocultar/Mostrar HUD");
        TryRegister(OverlayHotkeyAction.SilenceAlarm, MOD_CONTROL | MOD_ALT, VK_S, "Ctrl+Alt+S", "Silenciar Alarma");
    }

    /// <summary>
    /// Re-registers only the configurable Hide/Show hotkey while preserving fixed bindings.
    /// </summary>
    public HotkeyRegistrationStatus UpdateHideHotkey(uint modifiers, uint vk, string? display = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_hwnd == IntPtr.Zero)
        {
            const string msg = "No hay ventana activa para registrar el atajo de visibilidad.";
            return new HotkeyRegistrationStatus(OverlayHotkeyAction.ToggleVisibility, display ?? FormatHotkey(modifiers, vk), false, -1, msg);
        }

        int id = BaseHotkeyId + (int)OverlayHotkeyAction.ToggleVisibility;
        if (_registeredIds.Remove(id))
        {
            UnregisterHotKey(_hwnd, id);
            _idToAction.Remove(id);
        }

        _statuses.RemoveAll(s => s.Action == OverlayHotkeyAction.ToggleVisibility);
        _warnings.RemoveAll(w => w.Contains("Ocultar/Mostrar HUD", StringComparison.Ordinal));

        string effectiveDisplay = string.IsNullOrWhiteSpace(display)
            ? FormatHotkey(modifiers, vk)
            : display;

        return TryRegister(OverlayHotkeyAction.ToggleVisibility, modifiers, vk, effectiveDisplay, "Ocultar/Mostrar HUD");
    }

    /// <summary>
    /// Handles WM_HOTKEY messages received from an HwndSource hook.
    /// Returns true if the message matched a registered MoneyOverlay hotkey.
    /// </summary>
    public bool HandleWndProcMessage(int msg, IntPtr wParam, ref bool handled)
    {
        if (msg != Win32OverlayInterop.WM_HOTKEY)
            return false;

        int id = wParam.ToInt32();
        if (_idToAction.TryGetValue(id, out var action))
        {
            handled = true;
            HotkeyPressed?.Invoke(action);
            return true;
        }

        return false;
    }

    public void UnregisterAll()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (int id in _registeredIds)
            {
                UnregisterHotKey(_hwnd, id);
            }
        }

        _registeredIds.Clear();
        _idToAction.Clear();
        _statuses.Clear();
        _warnings.Clear();
    }

    public static string FormatHotkey(uint modifiers, uint vk)
    {
        var parts = new List<string>(4);
        if ((modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & MOD_WIN) != 0) parts.Add("Win");

        string keyName = vk switch
        {
            >= 0x30 and <= 0x39 => ((char)vk).ToString(),
            >= 0x41 and <= 0x5A => ((char)vk).ToString(),
            >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
            0x20 => "Space",
            0x1B => "Esc",
            0x09 => "Tab",
            0x0D => "Enter",
            0xC0 => "`",
            _ => $"0x{vk:X2}"
        };

        parts.Add(keyName);
        return string.Join("+", parts);
    }

    private HotkeyRegistrationStatus TryRegister(
        OverlayHotkeyAction action,
        uint modifiers,
        uint vk,
        string displayText,
        string label)
    {
        int id = BaseHotkeyId + (int)action;
        uint flags = modifiers | MOD_NOREPEAT;

        bool ok = RegisterHotKey(_hwnd, id, flags, vk);
        if (ok)
        {
            _registeredIds.Add(id);
            _idToAction[id] = action;
            var status = new HotkeyRegistrationStatus(action, displayText, true, 0, null);
            _statuses.Add(status);
            return status;
        }

        int error = Marshal.GetLastWin32Error();
        string reason = error == 1409
            ? "ya está en uso por otra aplicación"
            : $"error Win32 {error}";
        string warning = $"Conflicto de atajo '{displayText}' ({label}): {reason}.";

        _warnings.Add(warning);
        var failed = new HotkeyRegistrationStatus(action, displayText, false, error, warning);
        _statuses.Add(failed);
        return failed;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        HotkeyPressed = null;
    }
}
