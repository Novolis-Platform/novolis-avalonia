using Novolis.Work;

namespace Novolis.Avalonia.Work;

/// <summary>Snapshot the host passes into <see cref="WorkBoard"/>.</summary>
public sealed class WorkBoardState
{
    /// <summary>Active-item tracker. Selection and the close choice are written here.</summary>
    public WorkTracker? Tracker { get; init; }

    /// <summary>Whether the host can list and create issues.</summary>
    public bool Authenticated { get; init; }

    /// <summary>Whether the sign-in action should be offered.</summary>
    public bool CanSignIn { get; init; }

    /// <summary>Whether a sign-in poll is already running.</summary>
    public bool SigningIn { get; init; }

    /// <summary>Status line for the writer.</summary>
    public string Status { get; init; } = "";

    /// <summary>Open issues for the current project.</summary>
    public IReadOnlyList<WorkIssue> Issues { get; init; } = [];

    /// <summary>Templates offered when starting an item.</summary>
    public IReadOnlyList<IssueTemplate> Templates { get; init; } = [];
}
