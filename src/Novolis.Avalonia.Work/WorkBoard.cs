using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
    string _projectDraft = "";
    string _noteDraft = "";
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

    /// <summary>Title typed into the new-project field, trimmed.</summary>
    public string DraftProjectTitle => _projectDraft.Trim();

    /// <summary>Note typed for the active item, trimmed.</summary>
    public string DraftNote => _noteDraft.Trim();

    /// <summary>Project the writer just chose.</summary>
    public string? ChosenProjectId { get; private set; }

    /// <summary>Raised when the writer asks to sign in.</summary>
    public event EventHandler? SignInRequested;

    /// <summary>Raised when the writer confirms the start field.</summary>
    public event EventHandler? StartRequested;

    /// <summary>Raised after <see cref="ChosenProjectId"/> is set.</summary>
    public event EventHandler? ProjectRequested;

    /// <summary>Raised when the writer closes the active item.</summary>
    public event EventHandler? CloseIssueRequested;

    /// <summary>Raised when the writer reopens the active item.</summary>
    public event EventHandler? ReopenIssueRequested;

    /// <summary>Raised when the writer adds a note to the active item.</summary>
    public event EventHandler? AddNoteRequested;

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

    /// <summary>Clears the new-project field after the host has created the project.</summary>
    public void ClearProjectDraft() => _projectDraft = "";

    /// <summary>Clears the note field after the host has stored it.</summary>
    public void ClearNote() => _noteDraft = "";

    Control Build(WorkBoardState state)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Status(state.Status));
        if (!string.IsNullOrWhiteSpace(state.Notice))
            stack.Children.Add(Warning(state.Notice));
        if (!string.IsNullOrWhiteSpace(state.UserCode))
            stack.Children.Add(DeviceCode(state.UserCode));
        if (!state.Authenticated)
        {
            if (state.CanSignIn && !state.SigningIn)
                stack.Children.Add(Quiet("Sign in", "WorkSignIn", (_, _) => SignInRequested?.Invoke(this, EventArgs.Empty)));
            return stack;
        }

        if (state.CanSignIn && !state.SigningIn)
            stack.Children.Add(Quiet("Sign in", "WorkSignIn", (_, _) => SignInRequested?.Invoke(this, EventArgs.Empty)));
        if (state.Projects.Count > 0)
            stack.Children.Add(ProjectList(state));
        stack.Children.Add(IssueList(state));
        stack.Children.Add(ClosedList(state));
        if (state.Tracker?.Active is { } active)
            stack.Children.Add(ActiveItem(state, active));
        stack.Children.Add(StartForm(state));
        return stack;
    }

    Control ProjectList(WorkBoardState state)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Muted("Projects"));
        if (state.Projects.Count == 0)
            stack.Children.Add(Muted("No projects yet."));
        else
        {
            var list = new StackPanel { Spacing = 4 };
            foreach (var project in state.Projects)
                list.Children.Add(ProjectButton(state, project));
            stack.Children.Add(list);
        }

        return stack;
    }

    Control DeviceCode(string code)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        var box = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            MinWidth = 160,
            FontFamily = Profile.BodyFont,
        };
        AutomationProperties.SetName(box, "WorkDeviceCode");
        var copy = Quiet("Copy code", "WorkCopyCode", (_, _) => _ = CopyCodeAsync(code));
        row.Children.Add(box);
        row.Children.Add(copy);
        return row;
    }

    async Task CopyCodeAsync(string code)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null || string.IsNullOrWhiteSpace(code))
            return;
        await clipboard.SetTextAsync(code).ConfigureAwait(true);
        if (Content is StackPanel stack)
        {
            foreach (var child in stack.Children)
            {
                if (child is not StackPanel row)
                    continue;
                foreach (var item in row.Children)
                {
                    if (item is Button button && AutomationProperties.GetName(button) == "WorkCopyCode")
                        button.Content = "Copied";
                }
            }
        }
    }

    Button ProjectButton(WorkBoardState state, WorkProject project)
    {
        var selected = state.ProjectId == project.Id;
        var button = Quiet(project.Title, "WorkProject-" + project.Id.Value, (_, _) => ChooseProject(project));
        button.BorderBrush = selected ? Profile.ActionBrush : Profile.BorderBrush;
        return button;
    }

    Control ClosedList(WorkBoardState state)
    {
        if (state.ClosedIssues.Count == 0)
            return Muted("No closed work items.");
        var list = new StackPanel { Spacing = 4 };
        list.Children.Add(Muted("Closed"));
        foreach (var issue in state.ClosedIssues)
            list.Children.Add(IssueButton(state, issue));
        return list;
    }

    Control ActiveItem(WorkBoardState state, WorkIssue active)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Muted($"Working on #{active.Id.Value} {active.Title}"));
        if (!string.IsNullOrWhiteSpace(active.Body))
            stack.Children.Add(Muted(active.Body));
        foreach (var note in state.Notes)
            stack.Children.Add(Muted(note.Body));
        var noteBox = new TextBox
        {
            Text = _noteDraft,
            PlaceholderText = "Note",
            MinWidth = 320,
        };
        AutomationProperties.SetName(noteBox, "WorkNote");
        var add = Quiet("Add note", "WorkAddNote", (_, _) => AddNoteRequested?.Invoke(this, EventArgs.Empty));
        add.IsEnabled = !string.IsNullOrWhiteSpace(_noteDraft);
        noteBox.TextChanged += (_, _) =>
        {
            _noteDraft = noteBox.Text ?? "";
            add.IsEnabled = !string.IsNullOrWhiteSpace(_noteDraft);
        };
        stack.Children.Add(noteBox);
        stack.Children.Add(add);
        if (active.State == WorkIssueState.Closed)
            stack.Children.Add(Quiet("Reopen", "WorkReopen", (_, _) => ReopenIssueRequested?.Invoke(this, EventArgs.Empty)));
        else
            stack.Children.Add(Quiet("Close", "WorkClose", (_, _) => CloseIssueRequested?.Invoke(this, EventArgs.Empty)));
        stack.Children.Add(Quiet("Stop linking", "WorkStopLinking", (_, _) => Stop()));
        return stack;
    }

    Control IssueList(WorkBoardState state)
    {
        if (state.Issues.Count == 0)
            return Muted("No open work items.");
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

    void ChooseProject(WorkProject project)
    {
        ChosenProjectId = project.Id.Value;
        ProjectRequested?.Invoke(this, EventArgs.Empty);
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

    static TextBlock Warning(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Profile.WarningBrush,
            FontFamily = Profile.BodyFont,
        };
        AutomationProperties.SetName(block, "WorkNotice");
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
