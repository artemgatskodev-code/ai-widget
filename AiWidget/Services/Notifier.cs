using AiWidget.Platform;
using AiWidget.ViewModels;
using AiWidget.Views;

namespace AiWidget.Services;

/// <summary>Toasts for finished turns, permission prompts and limits running out.</summary>
public sealed class Notifier(Settings settings)
{
    /// <summary>Warnings already given: one per agent, window, threshold and reset period.</summary>
    private readonly HashSet<string> _limitWarned = new();

    public void TurnCompleted(AgentViewModel agent, SessionInfo session, TimeSpan? duration)
    {
        var text = string.IsNullOrEmpty(session.Project) ? "Task complete" : session.Project;
        if (duration is { } d) text += $" · in {Fmt.Elapsed(d)}";
        SessionToast(agent, session, $"{agent.Name} finished", text);
    }

    public void WaitingStarted(AgentViewModel agent, SessionInfo session)
    {
        var text = string.Join(": ", new[] { session.Project, session.Message }.Where(s => !string.IsNullOrEmpty(s)));
        SessionToast(agent, session, $"{agent.Name} needs permission", text);
    }

    /// <summary>Toasts once per window and threshold (per reset period) when what's left drops to 20% / 5%.</summary>
    public void CheckLimits(AgentViewModel agent)
    {
        if (!settings.LimitWarnings) return;
        foreach (var w in agent.Limits.Select(row => row.Window))
        {
            var level = LimitThresholds.LevelOf(w.Remaining);
            if (level == LimitLevel.Normal) continue;

            if (!_limitWarned.Add(WarningKey(agent, w, level))) continue;
            // Crossing straight to critical: don't also warn about running low later.
            if (level == LimitLevel.Critical) _limitWarned.Add(WarningKey(agent, w, LimitLevel.Low));

            var reset = w.ResetsAt is { } r ? $", resets in {Fmt.Duration(r - DateTimeOffset.Now)}" : "";
            Toast($"{agent.Name}: {w.Label} limit almost used up", $"{w.Remaining:0}% left{reset}", agent, onClick: null);
        }
    }

    private static string WarningKey(AgentViewModel agent, LimitWindow w, LimitLevel level) =>
        $"{agent.Name}|{w.Label}|{LimitThresholds.PercentOf(level)}|{w.ResetsAt:O}";

    private void SessionToast(AgentViewModel agent, SessionInfo session, string title, string text)
    {
        if (!settings.ToastEnabled) return;
        // The user is already looking at that window: the badge on the plate is enough.
        if (settings.QuietWhenFocused && WindowFocus.IsForeground(agent.Kind, session)) return;
        Toast(title, text, agent, onClick: () => SessionFocus.Focus(agent, session));
    }

    private void Toast(string title, string text, AgentViewModel agent, Action? onClick)
    {
        if (!settings.ToastEnabled) return;
        ToastWindow.Show(title, text, agent.Accent, settings.ExcludeFromCapture, onClick);
    }
}
