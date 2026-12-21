using System.IO;
using System.Windows;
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
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _searchSlotService = new TaskbarSearchSlotService();
        _searchSlotService.EnsureSlotReserved();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _searchSlotService?.RestoreIfModified();

        var settingsService = new SettingsService();
        var startupService = new StartupService();
        var taskbarTracker = new TaskbarTrackerService(Dispatcher);
        var geminiService = new GeminiAutomationService();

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

        _mainWindow = new MainWindow(settingsService, startupService, taskbarTracker, geminiService, settings);
        MainWindow = _mainWindow;
        _mainWindow.Show();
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
}
