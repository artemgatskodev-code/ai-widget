using AiWidget.Platform;
using AiWidget.ViewModels;

namespace AiWidget.Services;

public static class SessionFocus
{
    /// <summary>Jumps to the session's window (or, without one, to the session the agent finds most relevant).</summary>
    public static void Focus(AgentViewModel agent, SessionInfo? session)
    {
        var target = session ?? agent.FocusTarget();
        var result = WindowFocus.Focus(agent.Kind, target);
        Log.Write($"focus {agent.Name} session={target?.Project} {result}");
    }
}
