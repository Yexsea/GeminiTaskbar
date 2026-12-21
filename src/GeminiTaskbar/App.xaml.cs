using System.IO;
using System.Windows;
using System.Windows.Threading;
using GeminiTaskbar.Services;

namespace GeminiTaskbar;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Global\Yakishi_GeminiTaskbar_SingleInstance";

    private Mutex? _singleInstanceMutex;
    private TaskbarSearchSlotService? _searchSlotService;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        LogEvent("Starting GeminiTaskbar...");

        _searchSlotService = new TaskbarSearchSlotService();
        _searchSlotService.EnsureSlotReserved();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _searchSlotService?.RestoreIfModified();

        var settingsService = new SettingsService();
        var startupService = new StartupService();
        var taskbarTracker = new TaskbarTrackerService(Dispatcher);
        var geminiService = new GeminiAutomationService();
        var agyService = new AgyClientService();
        var perfMonitor = new PowerAndGameMonitorService();

        bool firstRun = !File.Exists(settingsService.SettingsFilePath);
        var settings = settingsService.Load();

        if (firstRun)
        {
            settingsService.Save(settings);
        }

        if (settings.StartWithWindows)
        {
            startupService.SetEnabled(true);
        }

        _mainWindow = new MainWindow(
            settingsService,
            startupService,
            taskbarTracker,
            geminiService,
            agyService,
            perfMonitor,
            settings);
        MainWindow = _mainWindow;
        _mainWindow.Show();

        LogEvent("GeminiTaskbar initialized.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _searchSlotService?.Dispose();

        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch
        {
            // Mutex may not be owned if exiting due to duplicate instance
        }

        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogEvent($"Dispatcher exception: {e.Exception}");
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LogEvent($"Domain exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
    }

    private static void LogEvent(string message)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yakishi",
                "GeminiTaskbar");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "app.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Never crash on diagnostics logging
        }
    }
}
