using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Services;

namespace GeminiTaskbar;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\Yakishi_GeminiTaskbar_SingleInstance";
    internal const string FocusRunningInstanceMessageName = "Yakishi_GeminiTaskbar_FocusRunningInstance";
    private const long MaxLogSizeBytes = 512 * 1024;
    private static readonly object LogLock = new();

    private Mutex? _singleInstanceMutex;
    private TaskbarSearchSlotService? _searchSlotService;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        SessionEnding += OnSessionEnding;

        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            uint focusMsg = NativeMethods.RegisterWindowMessage(FocusRunningInstanceMessageName);
            if (focusMsg != 0)
            {
                _ = NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, focusMsg, IntPtr.Zero, IntPtr.Zero);
            }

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
            // Respect the installer's startup checkbox choice instead of overriding it on first run.
            bool alreadyConfiguredByInstaller = startupService.HasAnyRegistration();
            if (alreadyConfiguredByInstaller)
            {
                settings.StartWithWindows = startupService.IsEnabled();
            }
            else
            {
                settings.StartWithWindows = false;
            }

            try
            {
                settingsService.Save(settings);
            }
            catch (Exception ex)
            {
                LogEvent($"Initial settings save failed: {ex.Message}");
            }
        }
        else
        {
            // Respect Windows Task Manager's StartupApproved state instead of re-enabling on launch.
            bool actualStartupEnabled = startupService.IsEnabled();
            if (settings.StartWithWindows != actualStartupEnabled)
            {
                settings.StartWithWindows = actualStartupEnabled;
            }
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

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        LogEvent($"Session ending ({e.ReasonSessionEnding}); shutting down cleanly.");
        _mainWindow?.RequestGracefulShutdown();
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

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogEvent($"Unobserved task exception: {e.Exception}");
        e.SetObserved();
    }

    internal static void LogEvent(string message)
    {
        try
        {
            lock (LogLock)
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Yakishi",
                    "GeminiTaskbar");
                Directory.CreateDirectory(dir);
                string logPath = Path.Combine(dir, "app.log");

                if (File.Exists(logPath) && new FileInfo(logPath).Length >= MaxLogSizeBytes)
                {
                    string oldLogPath = Path.Combine(dir, "app.old.log");
                    File.Move(logPath, oldLogPath, overwrite: true);
                }

                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Never crash on diagnostics logging
        }
    }
}
