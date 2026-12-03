using System.Windows;
using System.Windows.Threading;
using CalendarOverlay.Settings;

namespace CalendarOverlay;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private OverlayWindow? _overlay;
    private OverlayController? _controller;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\CalendarOverlay.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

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
        base.OnExit(e);
    }
}
