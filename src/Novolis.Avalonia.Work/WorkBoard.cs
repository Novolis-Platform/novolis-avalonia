using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Work;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Work;

/// <summary>
/// Lists open work items, starts one, and selects the item a commit will link.
/// Sign-in and the store stay in the host.
/// </summary>
public sealed class WorkBoard : UserControl
{
    WorkBoardState? _state;
    string _draft = "";
    string? _templateId;

    /// <summary>Creates an empty board.</summary>
    public WorkBoard()
    {
        Content = new StackPanel();
    }

    /// <summary>Title typed into the start field, trimmed.</summary>
    public string DraftTitle => _draft.Trim();

    /// <summary>Selected template id, when the writer picked one.</summary>
    public string? DraftTemplateId => _templateId;

    /// <summary>Raised when the writer asks to sign in.</summary>
    public event EventHandler? SignInRequested;

    /// <summary>Raised when the writer confirms the start field.</summary>
    public event EventHandler? StartRequested;

    /// <summary>Shows <paramref name="state"/> without discarding the title draft.</summary>
    public void Show(WorkBoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        Content = Build(state);
    }

    /// <summary>Clears the start field after the host has created the item.</summary>
    public void ClearDraft()
    {
        _draft = "";
        _templateId = null;
    }

    Control Build(WorkBoardState state)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Status(state.Status));
        if (!state.Authenticated)
        {
            if (state.CanSignIn && !state.SigningIn)
                stack.Children.Add(Quiet("Sign in", "WorkSignIn", (_, _) => SignInRequested?.Invoke(this, EventArgs.Empty)));
            return stack;
        }

        stack.Children.Add(IssueList(state));
        if (state.Tracker?.Active is { } active)
        {
            stack.Children.Add(Muted($"Working on #{active.Id.Value} {active.Title}"));
            stack.Children.Add(Quiet("Stop linking", "WorkStopLinking", (_, _) => Stop()));
        }

        stack.Children.Add(StartForm(state));
        return stack;
    }

    Control IssueList(WorkBoardState state)
    {
        if (state.Issues.Count == 0)
            return Muted("No open work items for this book.");
        var list = new StackPanel { Spacing = 4 };
        foreach (var issue in state.Issues)
            list.Children.Add(IssueButton(state, issue));
        return new ScrollViewer { MaxHeight = 240, Content = list };
    }

    Button IssueButton(WorkBoardState state, WorkIssue issue)
    {
        var selected = state.Tracker?.Active?.Id == issue.Id;
        var button = Quiet($"#{issue.Id.Value} {issue.Title}", "WorkIssue-" + issue.Id.Value, (_, _) => Choose(issue));
        button.BorderBrush = selected ? Profile.ActionBrush : Profile.BorderBrush;
        return button;
    }

    Control StartForm(WorkBoardState state)
    {
        var form = new StackPanel { Spacing = 8 };
        if (state.Templates.Count > 0)
            form.Children.Add(TemplateList(state.Templates));
        var title = new TextBox
        {
            Text = _draft,
            PlaceholderText = "Work item title",
            MinWidth = 320,
        };
        AutomationProperties.SetName(title, "WorkTitle");
        var start = Primary("Start work item");
        start.IsEnabled = !string.IsNullOrWhiteSpace(_draft);
        start.Click += (_, _) => StartRequested?.Invoke(this, EventArgs.Empty);
        title.TextChanged += (_, _) =>
        {
            _draft = title.Text ?? "";
            start.IsEnabled = !string.IsNullOrWhiteSpace(_draft);
        };
        form.Children.Add(title);
        form.Children.Add(start);
        return form;
    }

    ComboBox TemplateList(IReadOnlyList<IssueTemplate> templates)
    {
        var combo = new ComboBox
        {
            ItemsSource = templates,
            DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(IssueTemplate.Name)),
            MinWidth = 320,
            HorizontalAlignment = HorizontalAlignment.Left,
            PlaceholderText = "Template",
        };
        AutomationProperties.SetName(combo, "WorkTemplate");
        combo.SelectedItem = templates.FirstOrDefault(template =>
            string.Equals(template.Id, _templateId, StringComparison.OrdinalIgnoreCase));
        _templateId = (combo.SelectedItem as IssueTemplate)?.Id;
        combo.SelectionChanged += (_, _) => _templateId = (combo.SelectedItem as IssueTemplate)?.Id;
        return combo;
    }

    void Choose(WorkIssue issue)
    {
        if (_state?.Tracker is null)
            return;
        _state.Tracker.Select(issue);
        Show(_state);
    }

    void Stop()
    {
        _state?.Tracker?.Clear();
        if (_state is not null)
            Show(_state);
    }

    static TextBlock Status(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Profile.TextBrush,
            FontFamily = Profile.BodyFont,
        };
        AutomationProperties.SetName(block, "WorkStatus");
        return block;
    }

    static TextBlock Muted(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Profile.MutedBrush,
        FontFamily = Profile.BodyFont,
    };

    static Button Quiet(string label, string name, EventHandler<global::Avalonia.Interactivity.RoutedEventArgs> click)
    {
        var button = new Button
        {
            Content = label,
            Background = Brushes.Transparent,
            Foreground = Profile.TextBrush,
            BorderBrush = Profile.BorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(button, name);
        button.Click += click;
        return button;
    }

    static Button Primary(string label)
    {
        var button = new Button
        {
            Content = label,
            Background = Profile.ActionBrush,
            Foreground = Profile.OnActionBrush,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(button, "WorkStart");
        return button;
    }
}
