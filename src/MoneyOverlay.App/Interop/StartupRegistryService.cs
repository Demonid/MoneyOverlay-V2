using System.IO;
using Microsoft.Win32;

namespace MoneyOverlay.App.Interop;

/// <summary>
/// Manages per-user Windows auto-start entry under HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// </summary>
public sealed class StartupRegistryService
{
    public const string DefaultAppName = "MoneyOverlay";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly string _appName;

    public StartupRegistryService(string appName = DefaultAppName)
    {
        _appName = string.IsNullOrWhiteSpace(appName) ? DefaultAppName : appName;
    }

    public string AppName => _appName;

    public bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(_appName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            System.Diagnostics.Trace.TraceWarning($"StartupRegistryService.IsEnabled failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Enables or disables startup with Windows using Environment.ProcessPath.
    /// Returns true on success; populates <paramref name="errorMessage"/> on failure.
    /// </summary>
    public bool SetEnabled(bool enable, out string? errorMessage)
    {
        errorMessage = null;

        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    errorMessage = "No se pudo determinar la ruta del ejecutable actual.";
                    return false;
                }

                string command = $"\"{exePath}\" --minimized";
                key.SetValue(_appName, command, RegistryValueKind.String);
            }
            else
            {
                if (key.GetValue(_appName) is not null)
                    key.DeleteValue(_appName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ArgumentException)
        {
            errorMessage = $"No se pudo actualizar el inicio con Windows: {ex.Message}";
            System.Diagnostics.Trace.TraceWarning($"StartupRegistryService.SetEnabled({enable}) failed: {ex.Message}");
            return false;
        }
    }
}
