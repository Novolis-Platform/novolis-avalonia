using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Work;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Work;

/// <summary>
/// Close-after-push choice for the active work item. The host still decides when a push succeeded.
/// </summary>
public sealed class WorkCommitBar : UserControl
{
    WorkTracker? _tracker;
    bool _showing;

    /// <summary>Creates an empty bar.</summary>
    public WorkCommitBar()
    {
        Content = Hint("No work item. This commit is not linked.");
    }

    /// <summary>Shows the active item and the close choice.</summary>
    public void Show(WorkTracker? tracker)
    {
        _tracker = tracker;
        _showing = true;
        Content = Build(tracker);
        _showing = false;
    }

    Control Build(WorkTracker? tracker)
    {
        var issue = tracker?.Active;
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(Hint(Describe(tracker)));
        var box = new CheckBox
        {
            Content = "Close the work item after a successful push",
            IsEnabled = issue is not null,
            IsChecked = issue is not null && tracker!.CloseAfterPush,
            Foreground = Profile.TextBrush,
            FontFamily = Profile.BodyFont,
        };
        AutomationProperties.SetName(box, "WorkCloseAfterPush");
        box.IsCheckedChanged += (_, _) =>
        {
            if (_showing || _tracker is null)
                return;
            _tracker.CloseAfterPush = box.IsChecked == true;
            if (Content is StackPanel panel && panel.Children.Count > 0 && panel.Children[0] is TextBlock hint)
                hint.Text = Describe(_tracker);
        };
        stack.Children.Add(box);
        return stack;
    }

    static TextBlock Hint(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Profile.MutedBrush,
            FontFamily = Profile.BodyFont,
        };
        AutomationProperties.SetName(block, "WorkCommitHint");
        return block;
    }

    static string Describe(WorkTracker? tracker)
    {
        var issue = tracker?.Active;
        if (issue is null)
            return "No work item. This commit is not linked.";
        return tracker!.CloseAfterPush
            ? $"This commit closes #{issue.Id.Value} {issue.Title}."
            : $"This commit links #{issue.Id.Value} {issue.Title} and leaves it open.";
    }
}
