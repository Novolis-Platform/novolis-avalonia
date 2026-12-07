using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace Novolis.Avalonia.Mobile;

/// <summary>
/// Squishes a <see cref="TemplatedControl"/> by bottom padding when the platform input pane opens,
/// then invokes a caret-into-view callback. Never overlays content on the keyboard.
/// </summary>
public sealed class SoftKeyboardAvoidance : IDisposable
{
    readonly TemplatedControl _host;
    readonly Action? _ensureCaretVisible;
    readonly Thickness _basePadding;
    IInputPane? _inputPane;
    IInsetsManager? _insets;
    TopLevel? _top;
    Thickness _safeArea;
    bool _attached;
    bool _disposed;
    double _keyboardBottom;

    /// <summary>
    /// Creates avoidance for <paramref name="host"/>. Padding is applied to the host
    /// so children reflow (squish). <paramref name="ensureCaretVisible"/> runs after each adjust.
    /// </summary>
    public SoftKeyboardAvoidance(TemplatedControl host, Action? ensureCaretVisible = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _ensureCaretVisible = ensureCaretVisible;
        _basePadding = host.Padding;
        _host.AttachedToVisualTree += OnAttached;
        _host.DetachedFromVisualTree += OnDetached;
        if (_host.IsLoaded)
            Attach();
    }

    /// <summary>Current keyboard bottom inset applied to <see cref="Host"/>.</summary>
    public double KeyboardBottom => _keyboardBottom;

    /// <summary>
    /// System bars and display cutout, in device-independent pixels.
    /// The host does not pad this in: the screen should paint into it, and only
    /// the controls that would sit under the bars move inward.
    /// </summary>
    public Thickness SafeArea => _safeArea;

    /// <summary>Raised when <see cref="SafeArea"/> changes.</summary>
    public event EventHandler? SafeAreaChanged;

    /// <summary>Host that receives bottom padding while the keyboard is open.</summary>
    public TemplatedControl Host => _host;

    /// <summary>
    /// Applies a synthetic keyboard height (desktop / headless proof). Pass 0 to clear.
    /// </summary>
    public void SimulateKeyboardBottom(double height) =>
        ApplyInset(global::System.Math.Max(0, height));

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Detach();
        _host.AttachedToVisualTree -= OnAttached;
        _host.DetachedFromVisualTree -= OnDetached;
        _host.Padding = _basePadding;
    }

    void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) => Attach();

    void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) => Detach();

    void Attach()
    {
        if (_attached || _disposed)
            return;

        _top = TopLevel.GetTopLevel(_host);
        _inputPane = _top?.InputPane;
        if (_inputPane is not null)
            _inputPane.StateChanged += OnInputPaneStateChanged;

        if (_top is not null)
            _top.ScalingChanged += OnScalingChanged;

        _insets = _top?.InsetsManager;
        if (_insets is not null)
            _insets.SafeAreaChanged += OnInsetsChanged;

        _host.SizeChanged += OnHostSizeChanged;
        _attached = true;
        ReadSafeArea();
        SyncFromPane();
    }

    void Detach()
    {
        if (!_attached)
            return;

        if (_inputPane is not null)
            _inputPane.StateChanged -= OnInputPaneStateChanged;
        _inputPane = null;
        if (_insets is not null)
            _insets.SafeAreaChanged -= OnInsetsChanged;
        if (_top is not null)
            _top.ScalingChanged -= OnScalingChanged;
        _insets = null;
        _top = null;
        _safeArea = default;
        _keyboardBottom = 0;
        _host.SizeChanged -= OnHostSizeChanged;
        _attached = false;
        _host.Padding = _basePadding;
    }

    void OnInsetsChanged(object? sender, SafeAreaChangedArgs e) => ReadSafeArea();

    void OnScalingChanged(object? sender, EventArgs e)
    {
        // The first inset event often arrives before the surface density is known.
        // Re-read once scaling is real so a pixel value is not kept as a DIP.
        ReadSafeArea();
        SyncFromPane();
    }

    void ReadSafeArea()
    {
        var next = _insets?.SafeAreaPadding ?? default;
        if (next == _safeArea)
            return;

        _safeArea = next;
        SafeAreaChanged?.Invoke(this, EventArgs.Empty);
    }

    void OnInputPaneStateChanged(object? sender, InputPaneStateEventArgs e)
    {
        var rect = e.NewState == InputPaneState.Open ? e.EndRect : default;
        ApplyInset(SoftKeyboardLayout.BottomInset(rect, ResolveHostHeight()));
    }

    void OnHostSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ReadSafeArea();
        if (_keyboardBottom > 0 || _inputPane?.State == InputPaneState.Open)
            RequestCaretVisible();
    }

    void SyncFromPane()
    {
        double inset = 0;
        if (_inputPane is { State: InputPaneState.Open } pane)
            inset = SoftKeyboardLayout.BottomInset(pane.OccludedRect, ResolveHostHeight());
        ApplyInset(inset);
    }

    double ResolveHostHeight()
    {
        if (_host.Bounds.Height > 0)
            return _host.Bounds.Height;
        return TopLevel.GetTopLevel(_host)?.Bounds.Height ?? 0;
    }

    void ApplyInset(double keyboardBottom)
    {
        _keyboardBottom = global::System.Math.Max(0, keyboardBottom);
        _host.Padding = SoftKeyboardLayout.WithKeyboardBottom(_basePadding, _keyboardBottom);
        RequestCaretVisible();
    }

    void RequestCaretVisible()
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                _host.UpdateLayout();
                _ensureCaretVisible?.Invoke();
            },
            DispatcherPriority.Loaded);
    }
}
