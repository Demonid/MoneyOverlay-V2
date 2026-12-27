using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace MoneyOverlay.App.Services;

public sealed record UpdateCheckResult(
    bool IsSupported,
    bool UpdateAvailable,
    string? TargetVersion,
    string StatusMessage);

public sealed record UpdateDownloadResult(
    bool Succeeded,
    string StatusMessage);

/// <summary>
/// Wraps Velopack auto-updates backed by GitHub Releases.
/// Safely detects portable/dev/unpacked execution and never throws when not installed via Setup.exe.
/// </summary>
public sealed class AppUpdateService
{
    public const string RepoUrl = "https://github.com/Demonid/MoneyOverlay-V2";
    public const string PortableStatusMessage =
        "Modo portátil/desarrollo: instala Setup.exe para habilitar auto-actualizaciones";

    private readonly UpdateManager _updateManager;
    private readonly Action<string>? _logInfo;
    private readonly Action<string, Exception?>? _logError;
    private UpdateInfo? _pendingUpdate;

    public AppUpdateService(
        Action<string>? logInfo = null,
        Action<string, Exception?>? logError = null)
    {
        _logInfo = logInfo;
        _logError = logError;
        _updateManager = new UpdateManager(new GithubSource(RepoUrl, null, false));

        if (!IsInstalled)
        {
            StatusMessage = PortableStatusMessage;
        }
        else
        {
            StatusMessage = $"Versión actual v{CurrentVersion}";
        }
    }

    public bool IsInstalled => _updateManager.IsInstalled;

    public bool IsUpdatePendingRestart => _updateManager.UpdatePendingRestart is not null;

    public bool HasDownloadedUpdate => IsUpdatePendingRestart;

    public UpdateInfo? AvailableUpdate => _pendingUpdate;

    public string StatusMessage { get; private set; }

    public string CurrentVersion
    {
        get
        {
            var vpVersion = _updateManager.CurrentVersion;
            if (vpVersion is not null)
            {
                return vpVersion.ToString();
            }

            var asmVersion = Assembly.GetEntryAssembly()?.GetName().Version
                             ?? Assembly.GetExecutingAssembly().GetName().Version;
            if (asmVersion is null)
            {
                return "2.0.0";
            }

            return $"{asmVersion.Major}.{asmVersion.Minor}.{asmVersion.Build}";
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        if (!IsInstalled)
        {
            StatusMessage = PortableStatusMessage;
            return new UpdateCheckResult(false, false, null, PortableStatusMessage);
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            StatusMessage = "Buscando actualizaciones en GitHub...";

            var updateInfo = await _updateManager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (updateInfo is null)
            {
                _pendingUpdate = null;
                StatusMessage = $"Ya tienes la última versión (v{CurrentVersion}).";
                _logInfo?.Invoke(StatusMessage);
                return new UpdateCheckResult(true, false, null, StatusMessage);
            }

            _pendingUpdate = updateInfo;
            string targetVersion = updateInfo.TargetFullRelease.Version.ToString();
            StatusMessage = $"Nueva versión disponible: v{targetVersion}";
            _logInfo?.Invoke(StatusMessage);
            return new UpdateCheckResult(true, true, targetVersion, StatusMessage);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Comprobación cancelada.";
            return new UpdateCheckResult(true, false, null, StatusMessage);
        }
        catch (Exception ex)
        {
            _logError?.Invoke("Failed to check for updates via Velopack.", ex);
            StatusMessage = $"No se pudo comprobar actualizaciones: {ex.Message}";
            return new UpdateCheckResult(true, false, null, StatusMessage);
        }
    }

    public async Task<UpdateDownloadResult> DownloadUpdatesAsync(
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        if (!IsInstalled)
        {
            StatusMessage = PortableStatusMessage;
            return new UpdateDownloadResult(false, PortableStatusMessage);
        }

        if (_pendingUpdate is null)
        {
            StatusMessage = "No hay ninguna actualización seleccionada para descargar.";
            return new UpdateDownloadResult(false, StatusMessage);
        }

        try
        {
            string targetVersion = _pendingUpdate.TargetFullRelease.Version.ToString();
            StatusMessage = $"Descargando v{targetVersion}...";

            await _updateManager.DownloadUpdatesAsync(
                _pendingUpdate,
                pct => progress?.Report(Math.Clamp(pct, 0, 100)),
                ct).ConfigureAwait(false);

            StatusMessage = $"Actualización v{targetVersion} lista. Reinicia para instalar.";
            _logInfo?.Invoke(StatusMessage);
            return new UpdateDownloadResult(true, StatusMessage);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Descarga cancelada.";
            return new UpdateDownloadResult(false, StatusMessage);
        }
        catch (Exception ex)
        {
            _logError?.Invoke("Failed to download Velopack update.", ex);
            StatusMessage = $"Error al descargar actualización: {ex.Message}";
            return new UpdateDownloadResult(false, StatusMessage);
        }
    }

    public bool ApplyUpdatesAndRestart()
    {
        if (!IsInstalled)
        {
            StatusMessage = PortableStatusMessage;
            return false;
        }

        try
        {
            var asset = _pendingUpdate?.TargetFullRelease ?? _updateManager.UpdatePendingRestart;
            if (asset is null)
            {
                StatusMessage = "No hay actualización descargada pendiente de instalar.";
                return false;
            }

            _logInfo?.Invoke($"Applying update {asset.Version} and restarting.");
            _updateManager.ApplyUpdatesAndRestart(asset);
            return true;
        }
        catch (Exception ex)
        {
            _logError?.Invoke("Failed to apply Velopack update and restart.", ex);
            StatusMessage = $"Error al aplicar actualización: {ex.Message}";
            return false;
        }
    }
}
