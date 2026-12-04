using System.Runtime;
using AiWidget.Core.Providers;
using AiWidget.Core.Providers.Claude;
using AiWidget.Core.Providers.Codex;
using AiWidget.Core.Updates;
using AiWidget.Services;
using AiWidget.ViewModels;
using AiWidget.Views;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace AiWidget;

public partial class App : Application
{
    /// <summary>Running timers tick every second; relative times ("2m ago") and limits every this many seconds.</summary>
    private const int FullTickEvery = 20;

    private readonly CancellationTokenSource _cts = new();
    private readonly List<AgentSource> _sources = [];
    private TrayService? _tray;
    private MainWindow? _window;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        desktop.Exit += (_, _) => _tray?.Dispose();

        var settings = Settings.Load();
        var notifier = new Notifier(settings);

        var claude = new AgentViewModel(AgentKind.Claude, AgentLook.Claude);
        var codex = new AgentViewModel(AgentKind.Codex, AgentLook.Codex);
        AgentViewModel[] agents = [claude, codex];
        Connect(new ClaudeSource(), claude, notifier);
        Connect(new CodexSource(), codex, notifier);

        _window = new MainWindow(settings, agents, refreshLimits: RefreshLimits, exit: ExitApp);
        _tray = new TrayService(this, toggleWindow: () => _window.ToggleUserVisibility(), exit: ExitApp);

        var updater = new Updater(settings);
        updater.UpdateReady += version => Dispatcher.UIThread.Post(() => OfferUpdate(settings, updater, version));
        updater.Start(_cts.Token);

        foreach (var source in _sources) Start(source);
        StartClock(agents, notifier);
        _window.Show();
        ScheduleMemoryTrim();
    }

    /// <summary>Feeds what a source learns into its view model and the notifications, on the UI thread.</summary>
    private void Connect(AgentSource source, AgentViewModel agent, Notifier notifier)
    {
        static void Ui(Action action) => Dispatcher.UIThread.Post(action);

        source.SessionsChanged += s => Ui(() => agent.ApplySessions(s));
        source.ActivityChanged += a => Ui(() => agent.ApplyActivity(a));
        source.CommandStarted += (id, kind) => Ui(() => agent.NotifyCommand(id, kind));
        source.ModelsChanged += m => Ui(() => agent.ApplyModels(m));
        source.ToolFailed += id => Ui(() => agent.NotifyToolFailed(id));
        source.TokensUpdated += t => Ui(() => agent.ApplyTokens(t));
        source.Completed += (s, d) => Ui(() =>
        {
            agent.MarkDone(s, d);
            notifier.TurnCompleted(agent, s, d);
        });
        source.WaitingStarted += s => Ui(() => notifier.WaitingStarted(agent, s));
        source.LimitsUpdated += l => Ui(() =>
        {
            agent.ApplyLimits(l);
            notifier.CheckLimits(agent);
        });
        _sources.Add(source);
    }

    private void Start(AgentSource source) =>
        Task.Run(async () =>
        {
            try
            {
                await source.RunAsync(_cts.Token);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Log.Error($"{source.Kind} stopped", ex);
            }
        });

    private void StartClock(IReadOnlyList<AgentViewModel> agents, Notifier notifier)
    {
        var ticks = 0;
        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) =>
        {
            var full = ++ticks % FullTickEvery == 0;
            // Running timers only matter while the card is open; otherwise refresh on the full ticks.
            if (!full && _window?.IsCardOpen != true) return;
            foreach (var agent in agents)
            {
                agent.Tick(full);
                if (full) notifier.CheckLimits(agent);
            }
        };
        tick.Start();
    }

    /// <summary>The first pass reads today's transcripts in full; give that memory back once it's done.</summary>
    private static void ScheduleMemoryTrim() =>
        DispatcherTimer.RunOnce(() =>
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }, TimeSpan.FromSeconds(30));

    /// <summary>A new version is downloaded: offer the restart (toast and both menus); otherwise it goes in at the next start.</summary>
    private void OfferUpdate(Settings settings, Updater updater, ReleaseVersion version)
    {
        void Restart()
        {
            if (updater.Apply()) ExitApp();
        }

        _window?.OfferUpdate(version.ToString(), Restart);
        _tray?.OfferUpdate(version.ToString(), Restart);
        if (settings.ToastEnabled)
            ToastWindow.Show($"AI Widget {version} is ready", "Click to restart and update", UpdateAccent,
                settings.ExcludeFromCapture, Restart);
    }

    private static readonly IBrush UpdateAccent = new SolidColorBrush(Color.FromRgb(232, 135, 91));

    private void RefreshLimits()
    {
        foreach (var source in _sources) source.RequestLimitsRefresh();
    }

    private void ExitApp()
    {
        _cts.Cancel();
        _window?.SavePosition();
        _tray?.Dispose();
        _tray = null;
        ToastWindow.CloseAll();
        foreach (var source in _sources.OfType<IDisposable>()) source.Dispose();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
