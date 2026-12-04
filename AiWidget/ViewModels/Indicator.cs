namespace AiWidget.ViewModels;

/// <summary>What a tile shows.</summary>
public enum Indicator
{
    Idle,
    Working,
    Waiting,
    /// <summary>A turn finished and the user hasn't looked yet.</summary>
    Done,
}
