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

    /// <summary>Device code the writer can copy while GitHub approval is pending.</summary>
    public string? UserCode { get; init; }

    /// <summary>Status line for the writer.</summary>
    public string Status { get; init; } = "";

    /// <summary>Why a connected GitHub account is not supplying the list.</summary>
    public string? Notice { get; init; }

    /// <summary>Projects in the library tracker.</summary>
    public IReadOnlyList<WorkProject> Projects { get; init; } = [];

    /// <summary>Project whose items are listed.</summary>
    public WorkProjectId? ProjectId { get; init; }

    /// <summary>Open issues for the current project.</summary>
    public IReadOnlyList<WorkIssue> Issues { get; init; } = [];

    /// <summary>When true, the board fills a Work page (split list + rendered body).</summary>
    public bool PageLayout { get; init; }

    /// <summary>Scope line, e.g. owner · book title.</summary>
    public string? ScopeLine { get; init; }

    /// <summary>Open book title for the list header.</summary>
    public string? BookTitle { get; init; }

    /// <summary>Inbox (no workflow state yet).</summary>
    public IReadOnlyList<WorkIssue> InboxIssues { get; init; } = [];

    /// <summary>Working issues.</summary>
    public IReadOnlyList<WorkIssue> WorkingIssues { get; init; } = [];

    /// <summary>Todo issues.</summary>
    public IReadOnlyList<WorkIssue> TodoIssues { get; init; } = [];

    /// <summary>Backlog issues.</summary>
    public IReadOnlyList<WorkIssue> BacklogIssues { get; init; } = [];

    /// <summary>Whether the library project picker is shown (offline ledger only).</summary>
    public bool ShowProjectPicker { get; init; }

    /// <summary>Universe dropdown candidates (domain-inferred).</summary>
    public IReadOnlyList<string> UniverseOptions { get; init; } = [];

    /// <summary>Series dropdown candidates.</summary>
    public IReadOnlyList<string> SeriesOptions { get; init; } = [];

    /// <summary>Book dropdown candidates.</summary>
    public IReadOnlyList<string> BookOptions { get; init; } = [];

    /// <summary>Default universe for hierarchy picks.</summary>
    public string? DefaultUniverse { get; init; }

    /// <summary>Default series for hierarchy picks.</summary>
    public string? DefaultSeries { get; init; }

    /// <summary>Default book for hierarchy picks.</summary>
    public string? DefaultBook { get; init; }

    /// <summary>Labels admin preview is open (hierarchy upsert only).</summary>
    public bool LabelManageOpen { get; init; }

    /// <summary>Hierarchy upsert preview rows.</summary>
    public IReadOnlyList<WorkLabelPlanRow> LabelPlan { get; init; } = [];

    /// <summary>Outcome text after label upsert.</summary>
    public string? LabelSyncNotice { get; init; }

    /// <summary>Closed issues for the current project.</summary>
    public IReadOnlyList<WorkIssue> ClosedIssues { get; init; } = [];

    /// <summary>Open issues grouped by GitHub issue status, in display order.</summary>
    public IReadOnlyList<WorkStageGroup> Stages { get; init; } = [];

    /// <summary>Status choices for the preview dropdown. Empty when the repository has no issue statuses.</summary>
    public IReadOnlyList<WorkIssueStatus> StatusOptions { get; init; } = [];

    /// <summary>Notes on the active item.</summary>
    public IReadOnlyList<WorkComment> Notes { get; init; } = [];

    /// <summary>Templates offered when starting an item.</summary>
    public IReadOnlyList<IssueTemplate> Templates { get; init; } = [];
}
