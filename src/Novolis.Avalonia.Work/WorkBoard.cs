using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Novolis.Avalonia.Markdown;
using Novolis.Work;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Work;

/// <summary>
/// Work board: triage by workflow state, read Markdown, hierarchy dropdowns, Labels admin.
/// Sign-in and the store stay in the host.
/// </summary>
public sealed class WorkBoard : UserControl
{
    WorkBoardState? _state;
    WorkIssueId? _previewId;
    string _draft = "";
    string _projectDraft = "";
    string _noteDraft = "";
    string? _templateId;
    string? _pickUniverse;
    string? _pickSeries;
    string? _pickBook;
    bool _syncing;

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

    /// <summary>Universe hierarchy pick on the previewed issue.</summary>
    public string? PickedUniverse => string.IsNullOrWhiteSpace(_pickUniverse) ? null : _pickUniverse;

    /// <summary>Series hierarchy pick on the previewed issue.</summary>
    public string? PickedSeries => string.IsNullOrWhiteSpace(_pickSeries) ? null : _pickSeries;

    /// <summary>Book hierarchy pick on the previewed issue.</summary>
    public string? PickedBook => string.IsNullOrWhiteSpace(_pickBook) ? null : _pickBook;

    /// <summary>Issue shown in the preview column.</summary>
    public WorkIssueId? PreviewIssueId => _previewId;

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

    /// <summary>Raised when the writer opens Labels admin.</summary>
    public event EventHandler? ManageLabelsRequested;

    /// <summary>Raised when the writer cancels Labels admin.</summary>
    public event EventHandler? CancelLabelManageRequested;

    /// <summary>Raised when the writer confirms hierarchy label upsert.</summary>
    public event EventHandler? ConfirmLabelSyncRequested;

    /// <summary>Raised when the writer pins the previewed issue beside the editor.</summary>
    public event EventHandler? PinWorkingRequested;

    /// <summary>Raised when the writer unpins the previewed issue from the editor.</summary>
    public event EventHandler? UnpinWorkingRequested;

    /// <summary>Raised when the writer applies hierarchy dropdowns.</summary>
    public event EventHandler? HierarchyChanged;

    /// <summary>Raised with the GitHub status id when the writer changes the open stage.</summary>
    public event EventHandler<string>? StatusChangeRequested;

    /// <summary>Shows <paramref name="state"/> without discarding the title draft.</summary>
    public void Show(WorkBoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _previewId ??= DefaultPreview(state);
        if (_previewId is WorkIssueId current && !VisibleIssue(state, current))
            _previewId = DefaultPreview(state);
        SyncPicksFromPreview(state);
        _syncing = true;
        try
        {
            Content = state.PageLayout ? BuildPage(state) : BuildCompact(state);
        }
        finally
        {
            _syncing = false;
        }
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

    Control BuildCompact(WorkBoardState state)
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

        stack.Children.Add(IssueList(state.Issues));
        stack.Children.Add(StartForm(state));
        return stack;
    }

    Control BuildPage(WorkBoardState state)
    {
        var shell = new DockPanel { LastChildFill = true };
        var top = new StackPanel { Spacing = 6, Margin = new Thickness(12, 10, 12, 0) };
        if (!string.IsNullOrWhiteSpace(state.ScopeLine))
            top.Children.Add(Status(state.ScopeLine));
        if (!string.IsNullOrWhiteSpace(state.Notice))
            top.Children.Add(Warning(state.Notice));
        if (!string.IsNullOrWhiteSpace(state.UserCode))
            top.Children.Add(DeviceCode(state.UserCode));
        if (!state.Authenticated)
        {
            if (state.CanSignIn && !state.SigningIn)
                top.Children.Add(Quiet("Sign in", "WorkSignIn", (_, _) => SignInRequested?.Invoke(this, EventArgs.Empty)));
            DockPanel.SetDock(top, Dock.Top);
            shell.Children.Add(top);
            return shell;
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Quiet("Labels…", "WorkManageLabels", (_, _) => ManageLabelsRequested?.Invoke(this, EventArgs.Empty)));
        top.Children.Add(actions);
        if (state.LabelManageOpen)
            top.Children.Add(LabelsAdmin(state));
        else if (!string.IsNullOrWhiteSpace(state.LabelSyncNotice))
            top.Children.Add(Muted(state.LabelSyncNotice));
        DockPanel.SetDock(top, Dock.Top);
        shell.Children.Add(top);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("0.95*,1.05*") };
        grid.Children.Add(PageListColumn(state));
        grid.Children.Add(PagePreviewColumn(state));
        Grid.SetColumn(grid.Children[0], 0);
        Grid.SetColumn(grid.Children[1], 1);
        shell.Children.Add(grid);
        return shell;
    }

    Control LabelsAdmin(WorkBoardState state)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Muted("Upsert hierarchy labels from this library’s domain (Universe / Series / Book). Workflow states are separate."));
        foreach (var row in state.LabelPlan)
            stack.Children.Add(Muted($"{row.Label} · {row.Action}"));
        if (state.LabelPlan.Count == 0)
            stack.Children.Add(Muted("No hierarchy candidates in the open catalog."));
        var rowActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        rowActions.Children.Add(Quiet("Cancel", "WorkLabelCancel", (_, _) => CancelLabelManageRequested?.Invoke(this, EventArgs.Empty)));
        var confirm = Primary("Confirm upsert on GitHub", "WorkLabelConfirm");
        confirm.Click += (_, _) => ConfirmLabelSyncRequested?.Invoke(this, EventArgs.Empty);
        rowActions.Children.Add(confirm);
        stack.Children.Add(rowActions);
        return new Border
        {
            BorderBrush = Profile.BorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Child = stack,
        };
    }

    Control PageListColumn(WorkBoardState state)
    {
        var list = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        if (!string.IsNullOrWhiteSpace(state.BookTitle))
            list.Children.Add(new TextBlock
            {
                Text = state.BookTitle,
                FontWeight = FontWeight.SemiBold,
                Foreground = Profile.TextBrush,
            });
        if (state.CanSignIn && !state.SigningIn)
            list.Children.Add(Quiet("Sign in", "WorkSignIn", (_, _) => SignInRequested?.Invoke(this, EventArgs.Empty)));
        if (state.ShowProjectPicker && state.Projects.Count > 0)
            list.Children.Add(ProjectList(state));
        var pinned = state.WorkingIssues.Select(issue => issue.Id.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (state.WorkingIssues.Count == 0 && OpenCount(state) > 0)
            list.Children.Add(Muted("Pin an open item to keep it beside the editor while you write."));
        list.Children.Add(StateGroup(state, "Working (pinned)", state.WorkingIssues, accent: true));
        foreach (var stage in state.Stages)
            list.Children.Add(StateGroup(state, stage.Name, Without(stage.Issues, pinned)));
        list.Children.Add(StateGroup(state, "Open", Without(state.Issues, pinned).Where(issue => issue.State == WorkIssueState.Open).ToArray()));
        list.Children.Add(ClosedSection(state));
        list.Children.Add(StartForm(state));
        return new Border
        {
            BorderBrush = Profile.BorderBrush,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = list },
        };
    }

    Control StateGroup(WorkBoardState state, string title, IReadOnlyList<WorkIssue> issues, bool accent = false)
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(new TextBlock
        {
            Text = $"{title} ({issues.Count})",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = accent ? Profile.AccentBrush : Profile.MutedBrush,
        });
        if (issues.Count == 0)
            stack.Children.Add(Muted("—"));
        else
        {
            foreach (var issue in issues)
                stack.Children.Add(IssueButton(state, issue));
        }

        return stack;
    }

    Control ClosedSection(WorkBoardState state)
    {
        if (state.ClosedIssues.Count == 0)
            return Muted("No closed work items.");
        var expander = new Expander
        {
            Header = $"Closed ({state.ClosedIssues.Count})",
            IsExpanded = state.ClosedIssues.Any(issue => issue.Id == _previewId),
            Foreground = Profile.TextBrush,
        };
        var list = new StackPanel { Spacing = 4 };
        foreach (var issue in state.ClosedIssues)
            list.Children.Add(IssueButton(state, issue));
        expander.Content = list;
        return expander;
    }

    Control PagePreviewColumn(WorkBoardState state)
    {
        var preview = PreviewIssue(state);
        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        if (preview is null)
        {
            stack.Children.Add(Muted("Select a work item to read its description."));
            return stack;
        }

        stack.Children.Add(new TextBlock
        {
            Text = $"#{preview.Id.Value} {preview.Title}",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Profile.TextBrush,
            FontFamily = Profile.BodyFont,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
        });
        AutomationProperties.SetName(stack.Children[^1], "WorkPreviewTitle");
        stack.Children.Add(StageRow(state, preview));
        if (preview.State == WorkIssueState.Open)
        {
            var pinned = state.Tracker?.IsWorking(preview.Id) == true;
            stack.Children.Add(pinned
                ? Quiet("Unpin from editor", "WorkUnpin", (_, _) => UnpinWorkingRequested?.Invoke(this, EventArgs.Empty))
                : Quiet("Pin beside editor", "WorkPin", (_, _) => PinWorkingRequested?.Invoke(this, EventArgs.Empty)));
            stack.Children.Add(Muted("Scope (dropdowns · domain candidates)"));
            stack.Children.Add(HierarchyDropdowns(state));
        }

        stack.Children.Add(IssueMarkdownPreview(preview.Body));
        stack.Children.Add(Muted("Rendered Markdown from the GitHub issue body. Links resolve into this book when possible."));
        if (state.Tracker?.Active?.Id == preview.Id)
            stack.Children.Add(ActiveItem(state, preview));
        else
            stack.Children.Add(Quiet("Link commits to this item", "WorkLink-" + preview.Id.Value, (_, _) => Choose(preview)));
        return new ScrollViewer { Content = stack };
    }

    Control HierarchyDropdowns(WorkBoardState state)
    {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(HierarchyCombo("Universe", state.UniverseOptions, _pickUniverse, value => _pickUniverse = value));
        stack.Children.Add(HierarchyCombo("Series", state.SeriesOptions, _pickSeries, value => _pickSeries = value));
        stack.Children.Add(HierarchyCombo("Book", state.BookOptions, _pickBook, value => _pickBook = value));
        stack.Children.Add(Quiet("Apply scope", "WorkApplyScope", (_, _) => HierarchyChanged?.Invoke(this, EventArgs.Empty)));
        return stack;
    }

    static Control HierarchyCombo(string label, IReadOnlyList<string> options, string? selected, Action<string?> set)
    {
        var items = new List<string> { "(none)" };
        items.AddRange(options);
        var combo = new ComboBox
        {
            ItemsSource = items,
            SelectedItem = string.IsNullOrWhiteSpace(selected) ? "(none)" : selected,
            MinWidth = 280,
            HorizontalAlignment = HorizontalAlignment.Left,
            PlaceholderText = label,
        };
        AutomationProperties.SetName(combo, "WorkHierarchy" + label);
        combo.SelectionChanged += (_, _) =>
        {
            var value = combo.SelectedItem as string;
            set(string.IsNullOrWhiteSpace(value) || value == "(none)" ? null : value);
        };
        return combo;
    }

    static Control IssueMarkdownPreview(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return Muted("(No description)");
        var theme = Application.Current?.ActualThemeVariant == ThemeVariant.Light
            ? MarkdownPreviewTheme.GitHubLight
            : MarkdownPreviewTheme.StudioDark;
        var source = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        var html = MarkdownPreviewHtml.ToBodyHtml(source, theme);
        return new MarkdownPreviewPane
        {
            PreviewTheme = theme,
            DocumentBodyHtml = html,
            MinHeight = 200,
            MaxHeight = 520,
            VerticalAlignment = VerticalAlignment.Top,
        };
    }

    WorkIssue? PreviewIssue(WorkBoardState state)
    {
        if (_previewId is not WorkIssueId id)
            return null;
        return FindIssue(state, id);
    }

    void SyncPicksFromPreview(WorkBoardState state)
    {
        var preview = PreviewIssue(state);
        if (preview is null)
        {
            _pickUniverse = state.DefaultUniverse;
            _pickSeries = state.DefaultSeries;
            _pickBook = state.DefaultBook;
            return;
        }

        _pickUniverse = preview.Labels.FirstOrDefault(l => l.StartsWith("Universe - ", StringComparison.OrdinalIgnoreCase))
            ?? state.DefaultUniverse;
        _pickSeries = preview.Labels.FirstOrDefault(l => l.StartsWith("Series - ", StringComparison.OrdinalIgnoreCase))
            ?? state.DefaultSeries;
        _pickBook = preview.Labels.FirstOrDefault(l =>
                l.StartsWith("Book:", StringComparison.OrdinalIgnoreCase)
                || l.StartsWith("Book ", StringComparison.OrdinalIgnoreCase))
            ?? state.DefaultBook;
    }

    static WorkIssue? FindIssue(WorkBoardState state, WorkIssueId id)
    {
        foreach (var issue in AllIssues(state))
        {
            if (issue.Id.Equals(id))
                return issue;
        }

        return null;
    }

    static IEnumerable<WorkIssue> AllIssues(WorkBoardState state)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var issue in state.Issues)
        {
            if (seen.Add(issue.Id.Value))
                yield return issue;
        }

        foreach (var stage in state.Stages)
        {
            foreach (var issue in stage.Issues)
            {
                if (seen.Add(issue.Id.Value))
                    yield return issue;
            }
        }

        foreach (var group in new[] { state.InboxIssues, state.WorkingIssues, state.TodoIssues, state.BacklogIssues, state.ClosedIssues })
        {
            foreach (var issue in group)
            {
                if (seen.Add(issue.Id.Value))
                    yield return issue;
            }
        }
    }

    static bool VisibleIssue(WorkBoardState state, WorkIssueId id) => FindIssue(state, id) is not null;

    static WorkIssueId? DefaultPreview(WorkBoardState state)
    {
        if (state.WorkingIssues.Count > 0)
            return state.WorkingIssues[0].Id;
        var inProgress = state.Stages.FirstOrDefault(stage =>
            stage.Name.Equals("In progress", StringComparison.OrdinalIgnoreCase) && stage.Issues.Count > 0);
        if (inProgress is not null)
            return inProgress.Issues[0].Id;
        foreach (var stage in state.Stages)
        {
            if (stage.Issues.Count > 0)
                return stage.Issues[0].Id;
        }

        var unstaged = state.Issues.FirstOrDefault(issue => issue.State == WorkIssueState.Open);
        if (unstaged is not null)
            return unstaged.Id;
        foreach (var group in new[] { state.InboxIssues, state.TodoIssues, state.BacklogIssues })
        {
            if (group.Count > 0)
                return group[0].Id;
        }

        return state.ClosedIssues.Count > 0 ? state.ClosedIssues[0].Id : null;
    }

    static int OpenCount(WorkBoardState state) =>
        state.Issues.Count(issue => issue.State == WorkIssueState.Open)
        + state.Stages.Sum(stage => stage.Issues.Count)
        + state.WorkingIssues.Count;

    static WorkIssue[] Without(IReadOnlyList<WorkIssue> issues, HashSet<string> pinned) =>
        issues.Where(issue => !pinned.Contains(issue.Id.Value)).ToArray();

    Control StageRow(WorkBoardState state, WorkIssue preview)
    {
        var openOptions = state.StatusOptions.Where(option => option.KeepsOpen).ToArray();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (preview.State == WorkIssueState.Closed)
        {
            row.Children.Add(Muted(preview.Status?.Name ?? "Closed"));
            row.Children.Add(Quiet("Reopen", "WorkReopen", (_, _) => ReopenIssueRequested?.Invoke(this, EventArgs.Empty)));
            return row;
        }

        if (openOptions.Length == 0)
            row.Children.Add(Muted("Open"));
        else
            row.Children.Add(StageCombo(preview, openOptions));
        row.Children.Add(Quiet("Close", "WorkClose", (_, _) => CloseIssueRequested?.Invoke(this, EventArgs.Empty)));
        return row;
    }

    Control StageCombo(WorkIssue preview, IReadOnlyList<WorkIssueStatus> options)
    {
        var selected = options.FirstOrDefault(option =>
            preview.Status is not null
            && (string.Equals(option.Id, preview.Status.Id, StringComparison.Ordinal)
                || string.Equals(option.Name, preview.Status.Name, StringComparison.OrdinalIgnoreCase)));
        var combo = new ComboBox
        {
            ItemsSource = options,
            SelectedItem = selected,
            DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(WorkIssueStatus.Name)),
            MinWidth = 180,
            HorizontalAlignment = HorizontalAlignment.Left,
            PlaceholderText = "Stage",
        };
        AutomationProperties.SetName(combo, "WorkStage");
        combo.SelectionChanged += (_, _) =>
        {
            if (_syncing || combo.SelectedItem is not WorkIssueStatus status)
                return;
            if (preview.Status is not null && string.Equals(status.Id, preview.Status.Id, StringComparison.Ordinal))
                return;
            StatusChangeRequested?.Invoke(this, status.Id);
        };
        return combo;
    }

    Control ProjectList(WorkBoardState state)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Muted("Projects"));
        var list = new StackPanel { Spacing = 4 };
        foreach (var project in state.Projects)
        {
            var selected = state.ProjectId == project.Id;
            var button = Quiet(project.Title, "WorkProject-" + project.Id.Value, (_, _) =>
            {
                ChosenProjectId = project.Id.Value;
                ProjectRequested?.Invoke(this, EventArgs.Empty);
            });
            button.BorderBrush = selected ? Profile.ActionBrush : Profile.BorderBrush;
            list.Children.Add(button);
        }

        stack.Children.Add(list);
        return stack;
    }

    Control IssueList(IReadOnlyList<WorkIssue> issues)
    {
        if (issues.Count == 0)
            return Muted("No open work items.");
        var list = new StackPanel { Spacing = 4 };
        foreach (var issue in issues)
            list.Children.Add(IssueButton(_state!, issue));
        return new ScrollViewer { MaxHeight = 240, Content = list };
    }

    Control ActiveItem(WorkBoardState state, WorkIssue active)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(Muted($"Linked for next push · #{active.Id.Value}"));
        foreach (var note in state.Notes)
            stack.Children.Add(Muted(note.Body));
        var noteBox = new TextBox { Text = _noteDraft, PlaceholderText = "Note", MinWidth = 320 };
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
        stack.Children.Add(Quiet("Stop linking", "WorkStopLinking", (_, _) => Stop()));
        return stack;
    }

    Button IssueButton(WorkBoardState state, WorkIssue issue)
    {
        var preview = _previewId == issue.Id;
        var linked = state.Tracker?.Active?.Id == issue.Id;
        var button = Quiet($"#{issue.Id.Value} {issue.Title}", "WorkIssue-" + issue.Id.Value, (_, _) => Preview(issue));
        button.Background = preview ? Profile.RaisedBrush : Brushes.Transparent;
        button.BorderBrush = preview ? Profile.ActionBrush : Profile.BorderBrush;
        button.BorderThickness = new Thickness(linked ? 2 : 1);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    Control StartForm(WorkBoardState state)
    {
        var form = new StackPanel { Spacing = 8 };
        if (state.Templates.Count > 0)
        {
            var combo = new ComboBox
            {
                ItemsSource = state.Templates,
                DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(IssueTemplate.Name)),
                MinWidth = 320,
                HorizontalAlignment = HorizontalAlignment.Left,
                PlaceholderText = "Template",
            };
            AutomationProperties.SetName(combo, "WorkTemplate");
            combo.SelectedItem = state.Templates.FirstOrDefault(template =>
                string.Equals(template.Id, _templateId, StringComparison.OrdinalIgnoreCase));
            _templateId = (combo.SelectedItem as IssueTemplate)?.Id;
            combo.SelectionChanged += (_, _) => _templateId = (combo.SelectedItem as IssueTemplate)?.Id;
            form.Children.Add(combo);
        }

        var title = new TextBox { Text = _draft, PlaceholderText = "Work item title", MinWidth = 320 };
        AutomationProperties.SetName(title, "WorkTitle");
        var start = Primary("Start work item", "WorkStart");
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

    Control DeviceCode(string code)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var box = new TextBox { Text = code, IsReadOnly = true, MinWidth = 160 };
        AutomationProperties.SetName(box, "WorkDeviceCode");
        var copy = Quiet("Copy code", "WorkCopyCode", async (_, _) => await CopyCodeAsync(code));
        row.Children.Add(box);
        row.Children.Add(copy);
        return row;
    }

    async Task CopyCodeAsync(string code)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;
        await clipboard.SetTextAsync(code);
    }

    void Preview(WorkIssue issue)
    {
        _previewId = issue.Id;
        if (_state is not null)
            Show(_state);
    }

    void Choose(WorkIssue issue)
    {
        if (_state?.Tracker is null)
            return;
        _previewId = issue.Id;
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
        FontSize = 12,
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

    static Button Primary(string label, string name)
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
        AutomationProperties.SetName(button, name);
        return button;
    }
}
