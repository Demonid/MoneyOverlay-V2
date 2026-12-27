using System.Diagnostics;
using System.Threading;
using Velopack;

namespace MoneyOverlay.App;

public static class Program
{
    public const string SingleInstanceMutexName = "MoneyOverlay_V2_SingleInstance";
    public const string ShowDashboardEventName = "MoneyOverlay_V2_ShowDashboard";

    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack MUST run first before any WPF initialization.
        VelopackApp.Build().Run();

        using var singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var showEvent = EventWaitHandle.OpenExisting(ShowDashboardEventName);
                showEvent.Set();
            }
            catch (WaitHandleCannotBeOpenedException ex)
            {
                Trace.TraceWarning($"Single-instance show event not ready: {ex.Message}");
            }

            return;
        }

        using var dashboardEvent = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: ShowDashboardEventName);

        bool startMinimized = args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase)
            || string.Equals(a, "/minimized", StringComparison.OrdinalIgnoreCase));

        var app = new App(dashboardEvent, startMinimized);
        app.InitializeComponent();
        app.Run();
    }
}
