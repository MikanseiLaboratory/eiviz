using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;
using Eiviz.Host.I18n;
using Eiviz.Host.Interop;
using Eiviz.Host.Media;
using Eiviz.Host.Preview;

namespace Eiviz.Host;

public partial class App : Application
{
    internal Session Session { get; set; } = null!;
    internal IEivizBackend Backend { get; private set; } = null!;
    internal static bool IsRemote => HostRole.IsRemote;

    /// <summary>
    /// WinUI 3 has no <c>Application.MainWindow</c>; the host holds the window it created.
    /// </summary>
    internal Window? MainWindow { get; set; }

    private readonly UISettings _uiSettings = new();

    public App()
    {
        InitializeComponent();
        UnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ShutdownCleanup();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        HostLog.Install();
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        Loc.Apply(AppPrefs.Current.Language);
        ThemeService.Apply(AppPrefs.Current.Theme);
        // What a failed window load needs to be diagnosable: which theme the resources
        // were resolved against, and which theme dictionaries this build carries.
        HostLog.Write(
            "INFO",
            $"start {ThemeService.Describe()} version={HostVersion.Display}"
                + $" dir={AppContext.BaseDirectory} xaml={XamlPayloadStatus()}");
        _uiSettings.ColorValuesChanged += (_, _) => Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
        {
            if (AppPrefs.Current.Theme == AppThemeMode.System)
                ThemeService.Apply(AppThemeMode.System);
        });
        try
        {
            var commandLine = Environment.GetCommandLineArgs().Skip(1).ToArray();
            if (MixerNative.Ping() != 0x4549_5649)
            {
                // The mixer is either missing or from another build. Both happen in
                // development (a release `dotnet build` overwrites the debug cdylibs),
                // so the message names the file and what to do.
                throw new InvalidOperationException(Loc.T("msg.mixerMismatch"));
            }
            LoadRequiredProModule(commandLine);
            Session = Session.Default();
            if (HostRole.IsRemote)
                BootRemoteMixer();
            else
            {
                if (!await TryLoadStartupSessionAsync(commandLine))
                {
                    Exit();
                    return;
                }
                Backend = new LocalEivizBackend();
                BootMixer();
            }
            _started = true;
            var window = new MainWindow();
            MainWindow = window;
            HostWindows.CenterOnOwner(window, null);
            window.Activate();
        }
        catch (Exception ex)
        {
            HostLog.WriteCrash(ex, "startup");
            if (ex is Microsoft.UI.Xaml.Markup.XamlParseException)
                LogXamlFailure();
            // A startup failure must never look like a crash. The operator gets the
            // reason, what to do about it, and where the log is, and the process exits
            // with a code that says it failed.
            HostMessage.Show(
                $"{ex.Message}\n\n{Loc.T("msg.startupFailedHint")}\n{HostLog.DirectoryPath}",
                Loc.T("msg.startupFailed"),
                HostMessageButtons.Ok,
                HostMessageIcon.Error);
            Exit();
        }
    }

    /// <summary>
    /// A window that fails to load keeps its reason in the theme it resolved against, not
    /// in the exception: record which theme and which dictionaries this build had.
    /// </summary>
    private static void LogXamlFailure()
    {
        try
        {
            HostLog.Write("ERROR", $"xaml load failed: {ThemeService.Describe()}");
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
        }
    }

    /// <summary>
    /// The window is compiled XAML read from the install folder, so a partial or mixed
    /// install is a startup failure with no other symptom. Name the files it needs.
    /// </summary>
    private static string XamlPayloadStatus()
    {
        string[] needed = ["Eiviz.Host.pri", "App.xbf", "MainWindow.xbf", Path.Combine("Themes", "Theme.xbf")];
        var missing = needed
            .Where(name => !File.Exists(Path.Combine(AppContext.BaseDirectory, name)))
            .ToArray();
        return missing.Length == 0 ? "ok" : $"missing:{string.Join(',', missing)}";
    }

    private async Task<bool> TryLoadStartupSessionAsync(string[] args)
    {
        var path = args.Select(item => item.Trim('"'))
            .FirstOrDefault(item =>
                item.EndsWith(".eivz", StringComparison.OrdinalIgnoreCase)
                || item.EndsWith(".eivzx", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(path))
            return true;
        try
        {
            if (SessionStore.FileHasAssets(path))
            {
                var prompt = new ImportExportDialog(path);
                var imported = await ModalHost.ShowAsync(null, prompt);
                if (imported != true)
                    return true;
                Session = SessionStore.Import(path, prompt.SessionPath, prompt.MediaDirectory);
                AppPrefs.Current.RememberSession(prompt.SessionPath);
                return true;
            }
            Session = SessionStore.Load(path);
            AppPrefs.Current.RememberSession(path);
            return true;
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
            HostMessage.Show(ex.Message, Loc.T("msg.loadSession"));
            return false;
        }
    }

    internal void ReplaceDocument(Session session)
    {
        Session = session;
        if (MainWindow is MainWindow window)
            window.ReloadFromSession();
    }

    private void ReplaceSession(Session session)
    {
        Backend?.Dispose();
        foreach (var unit in Session.Units.ToArray())
            MixerNative.DestroyUnit(unit.Id);
        MixerNative.Destroy();
        Session = session;
        if (HostRole.IsRemote)
            BootRemoteMixer();
        else
        {
            Backend = new LocalEivizBackend();
            BootMixer();
        }
    }

    /// Restart the mixer and replace the main window so surfaces attach on first
    /// layout, the same as a cold start. Do not reuse HWNDs across mixer lifetimes.
    internal void ReloadSession(Session session)
    {
        using var allowClose = OnAirLock.AllowClose();
        var previous = MainWindow as MainWindow;
        previous?.CloseOwnedSurfaces();
        ReplaceSession(session);
        var next = new MainWindow();
        if (previous is not null)
        {
            var position = previous.AppWindow.Position;
            var size = previous.AppWindow.Size;
            next.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
                position.X, position.Y, size.Width, size.Height));
            if (HostWindows.Presenter(previous).State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized)
                HostWindows.Presenter(next).Maximize();
        }
        MainWindow = next;
        next.Activate();
        previous?.Close();
    }

    private static void LoadRequiredProModule(string[] args)
    {
        string? path = null;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--pro-module")
                path = args[i + 1];
        }
        if (MixerNative.ProPrepare(path) == 0)
            return;
        var reason = MixerNative.QueryProError();
        // The reason on its own ("no Pro module public key") does not tell an operator
        // what to do, so the path and the two real causes travel with it.
        throw new InvalidOperationException(
            string.IsNullOrWhiteSpace(path)
                ? Loc.Format("msg.proModuleMissing", reason)
                : Loc.Format("msg.proModuleRejected", path, reason));
    }

    private void BootMixer()
    {
        MixerNative.ThrowIfFailed(
            MixerNative.CreateWithBackend(
                AppPrefs.Current.CreateAbi,
                0,
                Session.Settings.MasterFpsNum,
                Session.Settings.MasterFpsDen),
            "GPU mixer initialization");
        MixerNative.VideoFormat = Session.Settings.InternalColorFormat == InternalColorFormat.Bgra
            ? MixerNative.FormatBgra
            : MixerNative.FormatUyvy;
        SessionStore.ReplaceRuntime(Session);
        // Whether the API is on belongs to the session; prefs only carries it from run to
        // run. A bind failure used to leave "off" in prefs, and the listener then never
        // came back on its own, so read the session's answer before starting it.
        AppPrefs.Current.NativeApiEnabled = Session.Settings.NativeApiEnabledValue;
        AppPrefs.Current.Save();
        // A fresh mixer has nothing configured yet, whatever the last one was left with.
        ApplyVmixApi(force: true);
        SessionStore.Publish(Session);
        // The mixer starts with no Replay at all, so a project that already has one needs
        // its settings and clip list pushed once. Without this the clips of an earlier
        // run have nothing to play from, even though the host shows them.
        if (!string.IsNullOrWhiteSpace(Session.ReplayJson))
        {
            MixerNative.ThrowIfFailed(
                MixerNative.ReplayConfigure(Session.ReplayJson),
                "Replay configure");
        }
        MixerApply.ApplySceneBuses(Session);
    }

    private void BootRemoteMixer()
    {
        MixerNative.ThrowIfFailed(
            MixerNative.CreateWithBackend(
                AppPrefs.Current.CreateAbi,
                0,
                60,
                1),
            "GPU mixer initialization");
        MixerNative.DefineGenerator(MixerNative.Black, MixerNative.GenSolid, 0, 0, 0, 1, 0);
        RemoteVideoCatalog.Start();
        Backend = new DisconnectedRemoteBackend();
    }

    internal async Task<(bool Ok, string Error)> TryConnectRemoteAsync(string url, string token)
    {
        var endpoint = url.Trim();
        try
        {
            var next = await RemoteEivizBackend.OpenAsync(endpoint, token ?? "");
            Backend?.Dispose();
            Backend = next;
            CredentialStore.Save(endpoint, token ?? "");
            AppPrefs.Current.RemoteUrl = endpoint;
            AppPrefs.Current.RememberRemote(endpoint);
            return (true, "");
        }
        catch (Exception ex)
        {
            HostLog.Write("ERROR", ex.Message);
            Backend ??= new DisconnectedRemoteBackend();
            return (false, ex.Message);
        }
    }

    internal void DisconnectRemote()
    {
        if (!HostRole.IsRemote)
            return;
        if (Backend is DisconnectedRemoteBackend)
            return;
        Backend?.Dispose();
        Backend = new DisconnectedRemoteBackend();
    }

    /// The API configuration the listeners were last configured with. Settings that do
    /// not touch the API leave it alone: stopping and rebinding a listener drops every
    /// client on it, and the port can still look taken while the old socket closes.
    private static string? _apiRequest;

    /// <param name="force">
    /// The mixer was just created, so nothing is listening and the cache describes an
    /// earlier mixer, not this one.
    /// </param>
    internal static void ApplyVmixApi(bool force = false)
    {
        var app = (App)Current;
        if (!force && ApiRequest(app) == _apiRequest)
            return;
        var settings = app.Session.Settings;
        var port = settings.VmixApiPort == 0 ? 8088u : settings.VmixApiPort;
        var user = settings.VmixApiUser ?? "";
        var password = settings.VmixApiPassword ?? "";
        ApplyHttpApi(app, settings, port, user, password);
        ApplyTcpApi(settings);
        ApplyNativeApi(app, settings);
        // Keep what was actually configured, not what was asked for: a busy HTTP port is
        // moved to the next free one, and asking for the moved port again is not a change.
        _apiRequest = ApiRequest(app);
    }

    /// Everything the three listeners are configured from, so an apply that would not
    /// change one of them can be skipped.
    private static string ApiRequest(App app)
    {
        var settings = app.Session.Settings;
        var prefs = AppPrefs.Current;
        return string.Join(
            '\u001f',
            settings.VmixApiEnabledValue,
            settings.VmixApiPort == 0 ? 8088u : settings.VmixApiPort,
            settings.VmixApiUser ?? "",
            settings.VmixApiPassword ?? "",
            settings.VmixTcpEnabledValue,
            prefs.NativeApiEnabled,
            prefs.NativeApiPort == 0 ? 9400u : prefs.NativeApiPort,
            prefs.NativeApiBind,
            prefs.NativeApiRole,
            prefs.ResolvedMediaDirectory,
            CredentialStore.Load("listen") ?? "");
    }

    private static void ApplyHttpApi(App app, SessionSettings settings, uint port, string user, string password)
    {
        var enabled = settings.VmixApiEnabledValue;
        var code = MixerNative.ApiConfigure(enabled ? 1u : 0u, port, user, password);
        if (code == 0)
            return;
        if (!enabled || code != 5)
            MixerNative.ThrowIfFailed(code, "Configure vMix HTTP API");

        var owner = ListenOwner(MixerNative.ApiListenOwnerText());
        if (port < 65535)
        {
            var next = port + 1;
            var retry = MixerNative.ApiConfigure(1, next, user, password);
            if (retry == 0)
            {
                settings.VmixApiPort = next;
                PersistHttpPort(app);
                HostLog.Write(
                    "WARN",
                    owner is null
                        ? $"vMix HTTP API listen failed on port {port}; listening on {next}"
                        : $"vMix HTTP API listen failed on port {port}; in use by {owner}; listening on {next}");
                QueueApiWarning(() => ShowHttpListenMoved(port, next, owner));
                return;
            }
            if (retry != 5)
                MixerNative.ThrowIfFailed(retry, "Configure vMix HTTP API");
            owner = ListenOwner(MixerNative.ApiListenOwnerText());
            port = next;
        }

        settings.VmixApiEnabled = false;
        var disable = MixerNative.ApiConfigure(0, port, user, password);
        if (disable != 0)
            HostLog.Write("WARN", $"disable vMix HTTP API after listen failure: {disable}");

        HostLog.Write(
            "WARN",
            owner is null
                ? $"vMix HTTP API listen failed on port {port}; disabled"
                : $"vMix HTTP API listen failed on port {port}; in use by {owner}; disabled");
        QueueApiWarning(() => ShowHttpListenFailed(port, owner));
    }

    private static string? ListenOwner(string ownerName) =>
        string.IsNullOrEmpty(ownerName) ? null : ownerName;

    private static void PersistHttpPort(App app)
    {
        var path = SessionStore.CurrentPath();
        if (!SessionStore.CanOverwrite(path))
            return;
        try
        {
            SessionStore.Save(app.Session, path!);
        }
        catch (Exception ex)
        {
            HostLog.Write("WARN", $"save HTTP port: {ex.Message}");
        }
    }

    private static void ApplyTcpApi(SessionSettings settings)
    {
        var enabled = settings.VmixTcpEnabledValue;
        var code = MixerNative.TcpConfigure(enabled ? 1u : 0u);
        if (code == 0)
            return;
        if (!enabled || code != 5)
            MixerNative.ThrowIfFailed(code, "Configure vMix TCP API");

        var owner = ListenOwner(MixerNative.TcpListenOwnerText());
        settings.VmixTcpEnabled = false;
        var disable = MixerNative.TcpConfigure(0);
        if (disable != 0)
            HostLog.Write("WARN", $"disable vMix TCP API after listen failure: {disable}");
        HostLog.Write(
            "WARN",
            owner is null
                ? "vMix TCP API listen failed on port 8099; disabled"
                : $"vMix TCP API listen failed on port 8099; in use by {owner}; disabled");
        QueueApiWarning(() => ShowTcpListenFailed(owner));
    }

    private static void ApplyNativeApi(App app, SessionSettings settings)
    {
        if (app.Backend.IsRemote)
            return;
        var prefs = AppPrefs.Current;
        var port = prefs.NativeApiPort == 0 ? 9400u : prefs.NativeApiPort;
        var bind = string.IsNullOrWhiteSpace(prefs.NativeApiBind) ? "127.0.0.1" : prefs.NativeApiBind.Trim();
        var enabled = prefs.NativeApiEnabled;
        var token = CredentialStore.Load("listen");
        var code = MixerNative.WsConfigureOwned(
            enabled ? 1u : 0u,
            bind,
            port,
            token,
            prefs.NativeApiRole ?? "admin",
            prefs.ResolvedMediaDirectory);
        if (code == 0)
            return;
        if (!enabled || code != 5)
            MixerNative.ThrowIfFailed(code, "Configure Protobuf WebSocket API");

        var owner = ListenOwner(MixerNative.WsListenOwnerText());
        // The configured state stays as it is. Switching the API off here would hide a
        // port conflict - one the operator can clear, or that a restart clears by
        // itself - behind a setting nobody changed, and the listener would never come
        // back on its own.
        HostLog.Write(
            "WARN",
            owner is null
                ? $"Protobuf WebSocket API listen failed on port {port}; disabled"
                : $"Protobuf WebSocket API listen failed on port {port}; in use by {owner}; disabled");
        QueueApiWarning(() => ShowWsListenFailed(port, owner));
    }

    private static void ShowHttpListenMoved(uint port, uint next, string? owner)
    {
        // A moved port is not a problem to solve: the server is running, the port is
        // remembered, and the log already says so. A dialog here would greet every
        // start on a machine where vMix owns 8088.
        var text = string.IsNullOrEmpty(owner)
            ? Loc.Format("msg.httpListenMoved", port, next)
            : Loc.Format("msg.httpListenMovedOwner", port, owner, next);
        HostLog.Write("WARN", text);
    }

    private static void ShowHttpListenFailed(uint port, string? owner)
    {
        var text = string.IsNullOrEmpty(owner)
            ? Loc.Format("msg.httpListenFailed", port)
            : Loc.Format("msg.httpListenFailedOwner", port, owner);
        ShowApiWarning(text);
    }

    private static void ShowTcpListenFailed(string? owner)
    {
        var text = string.IsNullOrEmpty(owner)
            ? Loc.T("msg.tcpListenFailed")
            : Loc.Format("msg.tcpListenFailedOwner", owner);
        // Another application owning 8099 (vMix) is a normal setup, not something the
        // operator can fix by reading a dialog: the TCP API is off and the log says
        // why. Only an unclaimed port that still refuses to open is worth a dialog.
        if (!string.IsNullOrEmpty(owner))
        {
            HostLog.Write("WARN", text);
            return;
        }
        ShowApiWarning(text);
    }

    private static void ShowWsListenFailed(uint port, string? owner)
    {
        var text = string.IsNullOrEmpty(owner)
            ? Loc.Format("msg.wsListenFailed", port)
            : Loc.Format("msg.wsListenFailedOwner", port, owner);
        ShowApiWarning(text);
    }

    private static void QueueApiWarning(Action show)
    {
        // The dispatcher is still draining layout when the listener is configured, so the
        // warning is queued behind it rather than shown from inside the call that failed.
        var app = (App)Current;
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => show());
    }

    private static void ShowApiWarning(string text)
    {
        // The listener warning arrives while the window is still laying out. The WPF host
        // showed a modal MessageBox here; in WinUI that runs a nested modal loop inside a
        // DispatcherQueue callback and re-enters layout and surface attach. The toast says
        // the same thing without blocking startup, and the log keeps the detail.
        var window = Current is App app ? app.MainWindow : null;
        HostLog.Write("WARN", text);
        try
        {
            StatusToast.Show(window, text);
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
        }
    }

    private void AttachInputs()
    {
        foreach (var input in Session.Inputs)
            AttachInput(input, network: false);
        foreach (var input in Session.Inputs)
            AttachInput(input, network: true);
    }

    private void AttachInput(InputEntry input, bool network)
    {
        try
        {
            switch (input.Kind)
            {
                case InputKind.Color:
                case InputKind.Bars:
                    if (network)
                        return;
                    MixerNative.ThrowIfFailed(
                        MixerNative.DefineGenerator(
                            input.Id,
                            input.Kind == InputKind.Bars ? MixerNative.GenBars : MixerNative.GenSolid,
                            input.ColorR,
                            input.ColorG,
                            input.ColorB,
                            1,
                            input.Scroll ? 1u : 0u),
                        "Define colour generator");
                    MixerNative.GeneratorSetTone(input.Id, input.ToneHz, input.ToneLevelDbfs);
                    break;
                case InputKind.Still when !network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerApply.LoadStill(input.Id, input.PathOrAddress);
                    break;
                case InputKind.Video when !network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerApply.StartVideo(
                        input.Id,
                        input.PathOrAddress,
                        input.VideoLoop,
                        input.VideoStartsPlaying,
                        input.FrameBufferFrames,
                        decodePath: input.DecodePath);
                    break;
                case InputKind.UVC when !network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerApply.StartUvc(input.Id, input.PathOrAddress, input.CaptureWidth, input.CaptureHeight, input.CaptureFpsNum, input.CaptureFpsDen, input.FrameBufferFrames, decodePath: input.DecodePath);
                    break;
                case InputKind.Desktop when !network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerApply.StartDesktop(
                        input.Id,
                        input.PathOrAddress,
                        input.DesktopCursor,
                        input.CaptureFpsNum == 0 ? 60u : input.CaptureFpsNum,
                        input.CaptureFpsDen == 0 ? 1u : input.CaptureFpsDen,
                        input.FrameBufferFrames);
                    break;
                case InputKind.OMT when network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerApply.ConnectOmt(
                        input.Id,
                        input.PathOrAddress,
                        input.UseGpu,
                        input.OmtDecodeExact,
                        input.FrameBufferFrames == 0 ? 1 : Math.Clamp(input.FrameBufferFrames, 1u, 8u),
                        input.BandwidthSave,
                        input.KeepFullOnMultiview,
                        input.OmtQuality);
                    break;
                case InputKind.DeckLink when network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerNative.ThrowIfFailed(
                        MixerNative.ConnectDeckLink(
                            input.Id,
                            input.PathOrAddress,
                            input.DecklinkMode,
                            input.FrameBufferFrames == 0 ? 1 : Math.Clamp(input.FrameBufferFrames, 1u, 8u)),
                        "DeckLink connect");
                    break;
                case InputKind.NDI when network && !string.IsNullOrWhiteSpace(input.PathOrAddress):
                    MixerApply.ConnectNdi(
                        input.Id,
                        input.PathOrAddress,
                        input.FrameBufferFrames == 0 ? 1 : Math.Clamp(input.FrameBufferFrames, 1u, 8u),
                        input.NdiQualityPolicy);
                    break;
                case InputKind.Mix when !network && input.MixTargetId != 0:
                    MixerApply.DefineMixInput(
                        input.Id,
                        input.MixTargetId,
                        InputKindNames.MixSourceKind(input.MixSource),
                        input.FrameBufferFrames == 0 ? 1 : Math.Clamp(input.FrameBufferFrames, 1u, 8u));
                    break;
                case InputKind.Audio when !network:
                    MixerApply.StartAudioCapture(input);
                    break;
                case InputKind.Replay:
                    break;
            }
        }
        catch (Exception ex)
        {
            HostLog.WriteException(ex);
        }
    }

    private bool _started;
    private DateTime _lastErrorToastUtc = DateTime.MinValue;

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        HostLog.WriteCrash(e.Exception, "dispatcher");
        // A failed startup leaves no usable session, so only a running switcher keeps going.
        if (!_started)
            return;
        e.Handled = true;
        var now = DateTime.UtcNow;
        if (now - _lastErrorToastUtc < TimeSpan.FromSeconds(3))
            return;
        _lastErrorToastUtc = now;
        try
        {
            StatusToast.Show(MainWindow, $"{Loc.T("msg.unexpectedError")}: {e.Exception.Message}");
        }
        catch (Exception toastError)
        {
            HostLog.WriteException(toastError);
        }
    }

    private void ShutdownCleanup()
    {
        Backend?.Dispose();
        if (!IsRemote)
        {
            foreach (var unit in Session?.Units.ToArray() ?? [])
                MixerNative.DestroyUnit(unit.Id);
        }
        MixerNative.Destroy();
    }
}
