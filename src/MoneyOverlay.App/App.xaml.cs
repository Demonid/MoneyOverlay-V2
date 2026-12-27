using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MoneyOverlay.App.Services;

namespace MoneyOverlay.App;

public partial class App : Application
{
    private readonly EventWaitHandle? _showDashboardEvent;
    private readonly bool _startMinimized;
    private readonly CancellationTokenSource _waiterCts = new();
    private AppController? _controller;
    private Task? _waiterTask;

    public App()
    {
    }

    public App(EventWaitHandle showDashboardEvent, bool startMinimized)
    {
        _showDashboardEvent = showDashboardEvent;
        _startMinimized = startMinimized;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        _controller = new AppController();
        _controller.Start(_startMinimized);

        if (_showDashboardEvent is not null)
        {
            _waiterTask = Task.Run(() => RunShowDashboardWaiter(_showDashboardEvent, _waiterCts.Token));
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _waiterCts.Cancel();
        if (_waiterTask is not null)
        {
            try
            {
                _waiterTask.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
                // Expected when canceled during shutdown.
            }
        }

        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;

        _controller?.Dispose();
        _controller = null;
        _waiterCts.Dispose();

        base.OnExit(e);
    }

    private void RunShowDashboardWaiter(EventWaitHandle showEvent, CancellationToken ct)
    {
        WaitHandle[] handles = [showEvent, ct.WaitHandle];
        while (!ct.IsCancellationRequested)
        {
            int signaled = WaitHandle.WaitAny(handles);
            if (signaled == 1 || ct.IsCancellationRequested)
            {
                break;
            }

            if (signaled == 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => _controller?.OpenDashboard(0));
            }
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _controller?.Logger.Error("Unhandled WPF dispatcher exception.", e.Exception);
        e.Handled = false;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        _controller?.Logger.Error($"Unhandled AppDomain exception (IsTerminating={e.IsTerminating}).", ex);
    }
}
