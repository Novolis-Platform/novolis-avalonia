using Avalonia;
using Avalonia.Controls;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

public sealed class ViewportStatusBar : UserControl
{
    private readonly SceneSessionService _session;
    private readonly TextBlock _text = new()
    {
        Margin = new Thickness(10, 4),
        FontSize = 12,
        Opacity = 0.9,
    };
    private string? _notice;
    private bool _shadedPreview;

    public ViewportStatusBar(SceneSessionService session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        Content = _text;
        GraphicalProfileBinding.Bind(_text, TextBlock.ForegroundProperty, Profile.TextResourceKey);
        _session.DocumentChanged += () => Refresh(_session);
        Refresh(_session);
    }

    public void SetNotice(string? notice)
    {
        _notice = notice;
        Refresh(_session);
    }

    public void SetShadedPreview(bool shaded)
    {
        _shadedPreview = shaded;
        Refresh(_session);
    }

    public void Refresh(SceneSessionService session)
    {
        var edit = session.Document.Edit;
        var pathHint = string.IsNullOrWhiteSpace(session.DocumentPath)
            ? "unsaved"
            : Path.GetFileName(session.DocumentPath);
        var display = _shadedPreview ? "Shaded" : edit.DisplayMode.ToString();
        var baseLine =
            $"{session.Document.Name} · {pathHint} · {edit.Mode} · {display} · components={edit.SelectionCount} · nodes={session.Document.Nodes.Count}";
        _text.Text = string.IsNullOrWhiteSpace(_notice) ? baseLine : $"{baseLine} · {_notice}";
    }
}
