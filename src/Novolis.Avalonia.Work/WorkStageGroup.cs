using Novolis.Work;

namespace Novolis.Avalonia.Work;

/// <summary>Open issues that share one GitHub issue status.</summary>
public sealed class WorkStageGroup
{
    /// <summary>Creates a stage group.</summary>
    public WorkStageGroup(string name, IReadOnlyList<WorkIssue> issues)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Issues = issues ?? [];
    }

    /// <summary>Status name, such as In progress.</summary>
    public string Name { get; }

    /// <summary>Issues in this stage.</summary>
    public IReadOnlyList<WorkIssue> Issues { get; }
}
