using System.Numerics;
using Analysis3D.Rendering;

namespace Analysis3D.Ui;

/// <summary>The 3D view: a window swap chain of the shared renderer. Left drag = orbit, right/middle drag = pan,
/// wheel = zoom, double click = frame all. What to draw comes from <see cref="Items"/>.</summary>
public sealed class ViewportControl : Control
{
    public Renderer? Renderer { get; private set; }
    public OrbitCamera Camera { get; } = new();
    /// <summary>Called on every paint: the items to draw and the box of what is shown.</summary>
    public Func<(IReadOnlyList<DrawItem> items, Vector3 min, Vector3 max)>? Items;
    public string? RendererError { get; private set; }

    RenderTarget? target;
    Point last;

    public ViewportControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
        BackColor = Theme.Preview;
        TabStop = true;
    }

    /// <summary>Make the renderer (once). Off-screen windows (ui-check) still get a device; null when D3D11 fails.</summary>
    public Renderer? EnsureRenderer()
    {
        if (Renderer != null || RendererError != null) return Renderer;
        try { Renderer = new Renderer(); }
        catch (Exception ex) { RendererError = ex.Message; }
        return Renderer;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var r = EnsureRenderer();
        if (r == null) return;
        try { target = r.CreateWindowTarget(Handle, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)); }
        catch (Exception ex) { RendererError = ex.Message; }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        target?.Dispose(); target = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (target != null && Renderer != null && ClientSize.Width > 0 && ClientSize.Height > 0) { Renderer.Resize(target, ClientSize.Width, ClientSize.Height); Invalidate(); }
    }

    /// <summary>Apply a changed Antialiasing setting to the window target.</summary>
    public void ApplySamples()
    {
        if (target != null && Renderer != null) Renderer.Resize(target, ClientSize.Width, ClientSize.Height);
        Invalidate();
    }

    public int ActiveSamples => target?.Samples ?? 1;

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Renderer == null || target == null || Items == null)
        {
            e.Graphics.Clear(Theme.Preview);
            if (RendererError != null) TextRenderer.DrawText(e.Graphics, "Direct3D 11 not available: " + RendererError, Font, ClientRectangle, Theme.TextMuted);
            return;
        }
        var (items, min, max) = Items();
        Renderer.Render(target, Camera, items, min, max);
        Renderer.Present(target);
    }

    /// <summary>The view rendered off screen at the control's size (DrawToBitmap cannot read a swap chain).</summary>
    public Bitmap? RenderBitmap()
    {
        if (Renderer == null || Items == null || Width <= 0 || Height <= 0) return null;
        using var t = Renderer.CreateOffscreenTarget(Width, Height);
        var (items, min, max) = Items();
        Renderer.Render(t, Camera, items, min, max);
        return Renderer.ReadBitmap(t);
    }

    protected override void OnMouseDown(MouseEventArgs e) { last = e.Location; Focus(); base.OnMouseDown(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.None) return;
        float dx = e.X - last.X, dy = e.Y - last.Y;
        last = e.Location;
        if (e.Button == MouseButtons.Left) Camera.Orbit(dx, dy);
        else Camera.Pan(dx, dy, Height);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Camera.Zoom(e.Delta / 120f);
        Invalidate();
    }

    public event EventHandler? FrameAllRequested;
    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); FrameAllRequested?.Invoke(this, EventArgs.Empty); }
}
