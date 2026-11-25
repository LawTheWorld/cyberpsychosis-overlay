using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.App.ViewModels;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Settings;

namespace Cyberpsychosis.App;

public partial class App : Application
{
    // One instance per data directory: an isolated CYBERPSYCHOSIS_HOME (tests, portable copies) gets its own lock.
    private static readonly string InstanceSuffix = InstanceScope();
    private static readonly string MutexName = @"Local\Cyberpsychosis.SingleInstance" + InstanceSuffix;
    private static readonly string ShowEventName = @"Local\Cyberpsychosis.ShowWindow" + InstanceSuffix;

    private static string InstanceScope()
    {
        var home = Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME");
        if (string.IsNullOrWhiteSpace(home)) return "";
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(home).ToUpperInvariant()));
        return "." + Convert.ToHexString(bytes, 0, 6);
    }
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private ApplicationHost? _host;
    private TrayIconService? _tray;
    private MainWindow? _window;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out var created);
        if (!created)
        {
            // Another instance owns the overlay and hotkey; just ask it to show itself.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown(0);
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (_exiting) return;
                Dispatcher.BeginInvoke(ShowWindow);
            }
        }) { IsBackground = true, Name = "Cyberpsychosis.SingleInstance" }.Start();

        Log.Initialize(AppPaths.LogsDir);
        Log.Info($"CYBERPSYCHOSIS {typeof(App).Assembly.GetName().Version} starting on {Environment.OSVersion}.");
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Unhandled exception", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Unobserved task exception", a.Exception); a.SetObserved(); };

        _host = new ApplicationHost(Dispatcher);
        try
        {
            _host.Initialize();
        }
        catch (Exception ex)
        {
            Log.Error("Initialisation failed", ex);
            Dialogs.Info("CYBERPSYCHOSIS could not start", ex.Message);
            Shutdown(1);
            return;
        }

        var vm = new MainViewModel(_host);
        _window = new MainWindow(vm, _host);
        MainWindow = _window;

        _tray = new TrayIconService(ShowWindow, () => _host.ToggleEffects(), () => _host.TogglePause(), () => Task.Run(() => _host.EmergencyStop("tray")), ExitApplication);
        _host.SessionStateChanged += UpdateTray;
        _host.Notification += (title, msg) =>
        {
            Log.Info($"Notification: {title} — {msg}");
            if (_host.Settings.Global.General.ShowTrayNotifications) _tray?.Notify(title, msg);
        };
        UpdateTray();

        // Compile the overlay shaders into the cache in the background so the first START is instant.
        Task.Run(Cyberpsychosis.Rendering.GraphicsDevice.WarmShaderCache);

        var renderIdx = Array.IndexOf(e.Args, "--render-pages");
        if (renderIdx >= 0 && renderIdx + 1 < e.Args.Length)
        {
            var dir = e.Args[renderIdx + 1];
            Dispatcher.BeginInvoke(async () =>
            {
                try { await QaTools.RenderPagesAsync(_window, vm, dir, true); }
                catch (Exception ex) { Log.Error("Page rendering failed", ex); }
                ExitApplication();
            });
            return;
        }
        var audioCheckIdx = Array.IndexOf(e.Args, "--audio-check");
        if (audioCheckIdx >= 0 && audioCheckIdx + 1 < e.Args.Length)
        {
            var file = e.Args[audioCheckIdx + 1];
            Task.Run(() =>
            {
                try { System.IO.File.WriteAllText(file, AudioQa.DeviceCheck()); }
                catch (Exception ex) { System.IO.File.WriteAllText(file, "AUDIO CHECK CRASHED: " + ex); }
                Dispatcher.BeginInvoke(ExitApplication);
            });
            return;
        }
        var exportIdx = Array.IndexOf(e.Args, "--export-sounds");
        if (exportIdx >= 0 && exportIdx + 1 < e.Args.Length)
        {
            var dir = e.Args[exportIdx + 1];
            Task.Run(() =>
            {
                try { AudioQa.ExportSounds(dir); }
                catch (Exception ex) { Log.Error("Sound export failed", ex); }
                Dispatcher.BeginInvoke(ExitApplication);
            });
            return;
        }
        var liveIdx = Array.IndexOf(e.Args, "--live-check");
        if (liveIdx >= 0 && liveIdx + 1 < e.Args.Length)
        {
            var file = e.Args[liveIdx + 1];
            Dispatcher.BeginInvoke(async () =>
            {
                try { System.IO.File.WriteAllText(file, await LiveCaptureCheck.RunAsync(_host, vm)); }
                catch (Exception ex) { System.IO.File.WriteAllText(file, "LIVE CHECK CRASHED: " + ex); }
                ExitApplication();
            });
            return;
        }
        var releaseIdx = Array.IndexOf(e.Args, "--release-check");
        if (releaseIdx >= 0 && releaseIdx + 1 < e.Args.Length)
        {
            var file = e.Args[releaseIdx + 1];
            Dispatcher.BeginInvoke(async () =>
            {
                try { System.IO.File.WriteAllText(file, await ReleaseCheck.RunAsync(_host, vm)); }
                catch (Exception ex) { System.IO.File.WriteAllText(file, "RELEASE CHECK CRASHED: " + ex); }
                ExitApplication();
            });
            return;
        }
        var selftestIdx = Array.IndexOf(e.Args, "--selftest");
        if (selftestIdx >= 0 && selftestIdx + 1 < e.Args.Length)
        {
            var file = e.Args[selftestIdx + 1];
            Dispatcher.BeginInvoke(() =>
            {
                try { System.IO.File.WriteAllText(file, QaTools.RunSelfTest(_host, vm)); }
                catch (Exception ex) { System.IO.File.WriteAllText(file, "SELFTEST CRASHED: " + ex); }
                ExitApplication();
            });
            return;
        }

        _host.FrameSources.PromptForConsent = true; // interactive run: Live Screen asks before the first capture
        var minimized = e.Args.Contains("--minimized") || _host.Settings.Global.General.StartMinimized;
        if (!minimized) _window.Show();
        else _tray.Notify("CYBERPSYCHOSIS", "Running in the tray. Effects are off until you start them.");
    }

    private void UpdateTray()
    {
        if (_host is null) return;
        _tray?.SetActive(_host.SessionRequested, _host.IsPaused, _host.ActiveHotkey?.ToString() ?? "tray menu");
    }

    public void ShowWindow()
    {
        if (_window is null) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Called when the user closes the window while "close to tray" is enabled.</summary>
    public void NotifyMinimizedToTray()
    {
        _tray?.Notify("Still running", "CYBERPSYCHOSIS is in the tray. Right-click the icon to stop effects or exit.");
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        try { _host?.Dispose(); } catch (Exception ex) { Log.Error("Shutdown error", ex); }
        _tray?.Dispose();
        _tray = null;
        _window?.ForceClose();
        Log.Info("Exited cleanly.");
        Log.Shutdown();
        _showEvent?.Set(); // release the single-instance thread
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Safety net: make sure overlays and the hotkey are released whatever path led here.
        if (!_exiting)
        {
            _exiting = true;
            try { _host?.Dispose(); } catch { }
            _tray?.Dispose();
        }
        try { _mutex?.ReleaseMutex(); } catch (ApplicationException) { }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI exception", e.Exception);
        // Keep the app alive but make sure nothing keeps rendering in an unknown state.
        try { _host?.EmergencyStop("ui exception"); } catch { }
        e.Handled = true;
        Dialogs.Info("Something went wrong", "Effects were stopped as a precaution. Details are in the diagnostics log.\n\n" + e.Exception.Message);
    }
}
