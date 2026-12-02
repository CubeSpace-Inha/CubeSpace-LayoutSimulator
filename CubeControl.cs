using System.Drawing.Drawing2D;

namespace PadSimulator;

/// <summary>물리 큐브 1개를 나타내는 드래그 가능한 패널.</summary>
public class CubeControl : Panel
{
    public int CubeIndex { get; }
    public Color CubeColor { get; }
    public IntPtr AssignedHandle { get; set; } = IntPtr.Zero;
    public string AssignedTitle { get; set; } = string.Empty;

    public event Action<CubeControl>? Moved;
    public event Action<CubeControl>? Dropped;

    private bool _dragging;
    private Point _dragStartMouse;
    private Point _dragStartLocation;

    // 실제 큐브 35.8 mm를 패드와 같은 비율로
    public static readonly int CubeSize = (int)Math.Round(35.8 * PadForm.PxPerMm);

    private static readonly Font LabelFont = new("Segoe UI", 9F, FontStyle.Bold);

    public CubeControl(int index, Color color)
    {
        CubeIndex = index;
        CubeColor = color;
        Size = new Size(CubeSize, CubeSize);
        Cursor = Cursors.SizeAll;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        _dragging = true;
        _dragStartMouse = Cursor.Position;
        _dragStartLocation = Location;
        BringToFront();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;

        var current = Cursor.Position;
        Location = new Point(
            _dragStartLocation.X + current.X - _dragStartMouse.X,
            _dragStartLocation.Y + current.Y - _dragStartMouse.Y);
        Moved?.Invoke(this);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging || e.Button != MouseButtons.Left) return;

        _dragging = false;
        Dropped?.Invoke(this);
    }

    public void RefreshLabel() => Invalidate();

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = RoundedRect(rect, 16);
        using var fill = new SolidBrush(CubeColor);
        g.FillPath(fill, path);
        using var border = new Pen(ControlPaint.Dark(CubeColor), 2);
        g.DrawPath(border, path);

        var text = AssignedHandle == IntPtr.Zero
            ? $"큐브 {CubeIndex}\n(미연결)"
            : $"큐브 {CubeIndex}\n{Truncate(AssignedTitle, 12)}";

        TextRenderer.DrawText(g, text, LabelFont, rect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
