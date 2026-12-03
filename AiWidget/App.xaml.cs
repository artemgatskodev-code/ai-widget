using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AiWidget.Providers;

namespace AiWidget;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _limitWarned = new();
    private TrayService? _tray;
    private MainWindow? _window;
    private Settings _settings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\AiWidget.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        _settings = Settings.Load();

        // Own simple glyphs (not brand logos): a spark for Claude, a terminal prompt for Codex.
        var claude = new AgentViewModel(AgentKind.Claude, "Claude",
            Geometry.Parse("M12,2 L14.2,9.8 L22,12 L14.2,14.2 L12,22 L9.8,14.2 L2,12 L9.8,9.8 Z"),
            Color.FromRgb(0xE8, 0x87, 0x5B), filledGlyph: true);
        var codex = new AgentViewModel(AgentKind.Codex, "Codex",
            Geometry.Parse("M4,6 L10,12 L4,18 M13,18 L20,18"),
            Color.FromRgb(0x7A, 0xB8, 0xFF), filledGlyph: false);

        var claudeStatus = new ClaudeStatusProvider();
        var claudeUsage = new ClaudeUsageProvider();
        var claudeTokens = new ClaudeTokenProvider();
        var claudeActivity = new ClaudeActivityProvider();
        var codexProvider = new CodexProvider();

        _window = new MainWindow(_settings, [claude, codex], refreshLimits: claudeUsage.RequestRefresh, exit: ExitApp);
        _tray = new TrayService(toggleWindow: ToggleWindow, exit: ExitApp);

        void OnUi(Action a) => Dispatcher.BeginInvoke(a);

        claudeStatus.SessionsChanged += s =>
        {
            claudeActivity.SetActive(s.Where(x => x.Status != AgentStatus.Idle).Select(x => x.Id));
            OnUi(() => claude.ApplySessions(s));
        };
        claudeActivity.Changed += t => OnUi(() => claude.ApplyTools(t));
        claudeActivity.ToolFailed += id => OnUi(() => claude.NotifyToolFailed(id));
        codexProvider.ToolFailed += id => OnUi(() => codex.NotifyToolFailed(id));
        claudeStatus.Completed += (s, d) => OnUi(() => OnCompleted(claude, s, d));
        claudeStatus.WaitingStarted += s => OnUi(() => OnWaiting(claude, s));
        claudeUsage.Updated += snap => OnUi(() => { claude.ApplyLimits(snap); CheckLimits(claude); });
        claudeTokens.Updated += t => OnUi(() => claude.ApplyTokens(t));
        claudeTokens.ModelsUpdated += m => OnUi(() => claude.ApplyModels(m));

        codexProvider.SessionsChanged += s => OnUi(() => codex.ApplySessions(s));
        codexProvider.Completed += (s, d) => OnUi(() => OnCompleted(codex, s, d));
        codexProvider.WaitingStarted += s => OnUi(() => OnWaiting(codex, s));
        codexProvider.LimitsUpdated += snap => OnUi(() => { codex.ApplyLimits(snap); CheckLimits(codex); });
        codexProvider.TokensUpdated += t => OnUi(() => codex.ApplyTokens(t));

        Start(claudeStatus.RunAsync);
        Start(claudeUsage.RunAsync);
        Start(claudeTokens.RunAsync);
        Start(claudeActivity.RunAsync);
        Start(codexProvider.RunAsync);

        // 1s tick for running timers; relative times and limits every 20s.
        var ticks = 0;
        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) =>
        {
            var full = ++ticks % 20 == 0;
            // Running timers only matter while the card is open; otherwise refresh every 20s.
            if (!full && _window?.IsCardOpen != true) return;
            claude.Tick(full);
            codex.Tick(full);
            if (full) { CheckLimits(claude); CheckLimits(codex); }
        };
        tick.Start();

        _window.Show();

        // The first pass reads today's transcripts in full; give that memory back once it's done.
        var trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        trim.Tick += (_, _) =>
        {
            trim.Stop();
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        };
        trim.Start();
    }

    private void OnCompleted(AgentViewModel vm, SessionInfo session, TimeSpan? duration)
    {
        vm.MarkDone(session, duration);
        var text = string.IsNullOrEmpty(session.Project) ? "Task complete" : session.Project;
        if (duration is { } d) text += $" · in {Fmt.Elapsed(d)}";
        Toast(vm, session, $"{vm.Name} finished", text);
    }

    private void OnWaiting(AgentViewModel vm, SessionInfo session)
    {
        var text = string.IsNullOrEmpty(session.Project) ? "" : session.Project;
        if (!string.IsNullOrEmpty(session.Message)) text = string.IsNullOrEmpty(text) ? session.Message : $"{text}: {session.Message}";
        Toast(vm, session, $"{vm.Name} needs permission", text);
    }

    private void Toast(AgentViewModel vm, SessionInfo? session, string title, string text)
    {
        if (!_settings.ToastEnabled || _tray is null) return;
        // The user is already looking at that window: the badge on the plate is enough.
        if (_settings.QuietWhenFocused && WindowFocus.IsForeground(vm.Kind, session)) return;
        _tray.Notify(title, text, onClick: () => FocusSession(vm, session));
    }

    /// <summary>Toast once per window and threshold (per reset period) when remaining drops to 20% / 5%.</summary>
    private void CheckLimits(AgentViewModel vm)
    {
        if (!_settings.LimitWarnings) return;
        foreach (var row in vm.Limits)
        {
            var w = row.Window;
            var remaining = w.Remaining;
            var threshold = remaining <= AgentViewModel.CriticalThreshold ? AgentViewModel.CriticalThreshold
                : remaining <= AgentViewModel.LowThreshold ? AgentViewModel.LowThreshold
                : 0;
            if (threshold == 0) continue;

            var key = $"{vm.Name}|{w.Label}|{threshold}|{w.ResetsAt:O}";
            if (!_limitWarned.Add(key)) continue;
            // Crossing straight to critical: don't also send the 20% warning later.
            if (threshold == AgentViewModel.CriticalThreshold) _limitWarned.Add($"{vm.Name}|{w.Label}|{AgentViewModel.LowThreshold}|{w.ResetsAt:O}");

            var reset = w.ResetsAt is { } r ? $", resets in {Fmt.Duration(r - DateTimeOffset.Now)}" : "";
            if (_settings.ToastEnabled)
                _tray?.Notify($"{vm.Name}: {w.Label} limit almost used up", $"{remaining:0}% left{reset}");
        }
    }

    public static void FocusSession(AgentViewModel vm, SessionInfo? session)
    {
        var target = session ?? vm.FocusTarget();
        var hwnd = WindowFocus.FindWindow(vm.Kind, target);
        bool ok; var via = "window";
        if (vm.Kind == AgentKind.Codex && WindowFocus.IsVsCodeSession(target))
        {
            // Bring the project's VS Code window forward first: VS Code hands the URI to the last active window.
            if (hwnd != IntPtr.Zero) WindowFocus.Activate(hwnd);
            via = "codex-uri"; ok = WindowFocus.OpenCodexChatInVsCode(target);
        }
        else if (vm.Kind == AgentKind.Claude && target is not null && WindowFocus.IsClaudeVsCodeExtensionSession(target))
        {
            // Same for the Claude Code extension: window first, then reveal the session's tab.
            if (hwnd != IntPtr.Zero) WindowFocus.Activate(hwnd);
            via = "claude-uri"; ok = WindowFocus.OpenClaudeSessionInVsCode(target);
        }
        else
        {
            ok = hwnd != IntPtr.Zero ? WindowFocus.Activate(hwnd)
                : vm.Kind == AgentKind.Codex && WindowFocus.ReopenCodex();
        }
        Log.Write($"focus {vm.Name} session={target?.Project} hwnd={hwnd} via={via} ok={ok}");
    }

    private void Start(Func<CancellationToken, Task> run) =>
        Task.Run(async () =>
        {
            try { await run(_cts.Token); }
            catch (OperationCanceledException) { }
        });

    private void ToggleWindow()
    {
        _window?.ToggleUserVisibility();
    }

    private void ExitApp()
    {
        _cts.Cancel();
        _window?.SavePosition();
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
