namespace AiWidget.ViewModels;

/// <summary>A running session in the hover card.</summary>
public sealed class SessionRowViewModel(SessionInfo session, string? model) : ObservableObject
{
    private SessionInfo _s = session;
    private string? _model = model;

    public string Project => string.IsNullOrEmpty(_s.Project) ? "no project" : _s.Project;

    public string Model => Fmt.ModelName(_model);
    public bool HasModel => !string.IsNullOrEmpty(_model);
    public bool IsWaiting => _s.Status == AgentStatus.Waiting;

    public string Text
    {
        get
        {
            var what = IsWaiting ? "needs permission" : "working";
            return _s.Started is { } st ? $"{what} {Fmt.Elapsed(DateTimeOffset.Now - st)}" : what;
        }
    }

    public string? Message => IsWaiting ? _s.Message : null;

    /// <summary>Just the running time ("4m 12s"); the status is shown by the dot colour.</summary>
    public string Time => _s.Started is { } st ? Fmt.Elapsed(DateTimeOffset.Now - st) : "";

    public void Update(SessionInfo s, string? model)
    {
        _s = s;
        _model = model;
        Raise(nameof(Project), nameof(Model), nameof(HasModel), nameof(IsWaiting), nameof(Text), nameof(Time), nameof(Message));
    }

    public void Tick() => Raise(nameof(Text), nameof(Time));
}
