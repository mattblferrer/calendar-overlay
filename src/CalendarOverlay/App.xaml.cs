using System.Windows;
using System.Windows.Threading;
using CalendarOverlay.Settings;
using CalendarOverlay.Startup;

namespace CalendarOverlay;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _exitSignal;
    private OverlayWindow? _overlay;
    private OverlayController? _controller;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A downloaded exe offers to install itself (or replace an older installed copy) and starts that instead.
        if (Installer.OfferInstall())
        {
            Shutdown();
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\CalendarOverlay.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        // A newer copy being installed asks this one to exit, so it can replace the exe.
        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Installer.ExitEventName);
        ThreadPool.RegisterWaitForSingleObject(_exitSignal, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            Log.Write("Closing for a new version");
            Shutdown();
        }), null, Timeout.Infinite, executeOnlyOnce: true);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Write($"Unobserved task exception: {args.Exception}");
            args.SetObserved();
        };

        Log.Write("Starting");
        var settings = AppSettings.Load();
        _overlay = new OverlayWindow(settings);
        _overlay.ExitRequested += () => Shutdown();
        _overlay.Start();

        _controller = new OverlayController(_overlay, settings, TimeProvider.System);
        await _controller.StartAsync();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A widget that silently disappears is worse than one that logs and keeps going.
        Log.Write($"Unhandled UI exception: {e.Exception}");
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Write("Exiting");
        _controller?.Stop();
        _overlay?.Close();
        _singleInstance?.Dispose();
        _exitSignal?.Dispose();
        base.OnExit(e);
    }
}
