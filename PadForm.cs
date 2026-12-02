using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace PadSimulator;

/// <summary>
/// 패드 위에 큐브를 드래그해서 올리면, 큐브의 좌우 위치에 따라
/// 실제 열린 창들이 그 자리에 맞춰 실시간으로 분할 배치되는 시뮬레이터.
/// </summary>
public class PadForm : Form
{
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y,
        int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    private static readonly Color[] CubeColors =
    {
        Color.FromArgb(79, 195, 247),
        Color.FromArgb(129, 199, 132),
        Color.FromArgb(255, 183, 77),
        Color.FromArgb(186, 104, 200),
    };

    private readonly Panel _pad;
    private readonly List<CubeControl> _cubes = new();
    private readonly Label _statusLabel;

    // 실제 크기 비율로 그린다: 패드에서 보이는 창(덮개 창 199 × 132 mm), 큐브 35.8 mm
    public const double PxPerMm = 3.0;
    private const double PadWidthMm = 199, PadHeightMm = 132;
    private static int Mm(double mm) => (int)Math.Round(mm * PxPerMm);

    // 보관함은 패드 오른쪽 2 × 2
    private static readonly Point[] TraySlots =
    {
        new(660, 80), new(780, 80), new(660, 200), new(780, 200),
    };

    public PadForm()
    {
        Text = "CUBE SPACE - 패드 시뮬레이터";
        ClientSize = new Size(900, 520);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(30, 30, 34);
        TopMost = true;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        var titleLabel = new Label
        {
            Text = "큐브를 패드 위로 드래그해서 올려보세요. 같은 열에 큐브를 여러 개 놓으면 위아래로도 나뉩니다. 우클릭으로 창을 연결하세요.",
            ForeColor = Color.Gainsboro,
            Location = new Point(40, 16),
            Size = new Size(820, 24),
        };

        _pad = new Panel
        {
            Location = new Point(40, 50),
            Size = new Size(Mm(PadWidthMm), Mm(PadHeightMm)),
            BackColor = Color.FromArgb(30, 30, 34),
        };
        _pad.Paint += Pad_Paint;

        var trayLabel = new Label
        {
            Text = "큐브 보관함",
            ForeColor = Color.Gainsboro,
            Location = new Point(660, 50),
            Size = new Size(230, 22),
        };

        _statusLabel = new Label
        {
            Location = new Point(40, 462),
            Size = new Size(680, 44),
            ForeColor = Color.FromArgb(160, 220, 160),
            Text = "패드가 비어 있습니다. 큐브를 패드 위로 올리고 창을 연결하세요.",
        };

        var resetButton = new Button
        {
            Text = "전체 초기화",
            Location = new Point(730, 462),
            Size = new Size(130, 32),
            FlatStyle = FlatStyle.Flat,
        };
        resetButton.Click += (_, _) => ResetAll();

        Controls.Add(titleLabel);
        Controls.Add(_pad);
        Controls.Add(trayLabel);
        Controls.Add(_statusLabel);
        Controls.Add(resetButton);

        for (int i = 0; i < TraySlots.Length; i++)
        {
            var cube = new CubeControl(i + 1, CubeColors[i]) { Location = TraySlots[i] };
            cube.Moved += _ => RecomputeLayout();
            cube.Dropped += Cube_Dropped;
            cube.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) ShowAssignMenu(cube);
            };

            Controls.Add(cube);
            cube.BringToFront();
            _cubes.Add(cube);
        }
    }

    private bool IsOnPad(CubeControl cube)
    {
        var center = new Point(cube.Left + cube.Width / 2, cube.Top + cube.Height / 2);
        return _pad.Bounds.Contains(center);
    }

    // TopMost=true를 유지해도 SetForegroundWindow로 다른 창을 활성화하면
    // Windows가 topmost 순서를 흐트러뜨릴 때가 있어, 껐다 켜서 강제로 맨 위로 재고정한다.
    private void KeepPadOnTop()
    {
        TopMost = false;
        TopMost = true;
    }

    private void Cube_Dropped(CubeControl cube)
    {
        if (!IsOnPad(cube))
        {
            cube.Location = TraySlots[cube.CubeIndex - 1];
            if (cube.AssignedHandle != IntPtr.Zero)
                ShowWindow(cube.AssignedHandle, SW_MINIMIZE);
        }
        else if (cube.AssignedHandle != IntPtr.Zero)
        {
            ShowWindow(cube.AssignedHandle, SW_RESTORE);
            SetForegroundWindow(cube.AssignedHandle);
            KeepPadOnTop();
        }

        RecomputeLayout();
    }

    private void ShowAssignMenu(CubeControl cube)
    {
        var menu = new ContextMenuStrip();
        var windows = GetOpenWindows();

        if (windows.Count == 0)
        {
            menu.Items.Add("열려있는 창이 없습니다").Enabled = false;
        }
        else
        {
            foreach (var (handle, title) in windows)
            {
                var item = new ToolStripMenuItem(title);
                item.Click += (_, _) =>
                {
                    cube.AssignedHandle = handle;
                    cube.AssignedTitle = title;
                    cube.RefreshLabel();
                    RecomputeLayout();
                    if (IsOnPad(cube))
                    {
                        SetForegroundWindow(cube.AssignedHandle);
                        KeepPadOnTop();
                    }
                };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new ToolStripSeparator());
        var clearItem = new ToolStripMenuItem("연결 해제");
        clearItem.Click += (_, _) =>
        {
            cube.AssignedHandle = IntPtr.Zero;
            cube.AssignedTitle = string.Empty;
            cube.RefreshLabel();
            RecomputeLayout();
        };
        menu.Items.Add(clearItem);

        menu.Show(Cursor.Position);
    }

    // 같은 열로 볼지 새 열로 나눌지를 가르는 x축 간격 기준 (패드 너비 대비 비율).
    private const double ColumnGapThreshold = 0.15;

    private double XFrac(CubeControl c) => Math.Clamp((c.Left + c.Width / 2.0 - _pad.Left) / _pad.Width, 0.0, 1.0);
    private double YFrac(CubeControl c) => Math.Clamp((c.Top + c.Height / 2.0 - _pad.Top) / _pad.Height, 0.0, 1.0);

    private static double[] GenerateBoundaries(IReadOnlyList<double> sortedCenters)
    {
        int n = sortedCenters.Count;
        var bounds = new double[n + 1];
        bounds[0] = 0.0;
        bounds[n] = 1.0;
        for (int i = 1; i < n; i++)
            bounds[i] = (sortedCenters[i - 1] + sortedCenters[i]) / 2.0;
        return bounds;
    }

    /// <summary>
    /// 두 가지로 나눠 보고 큐브 자리에 더 잘 맞는 쪽을 고른다.
    /// 열 먼저: x가 가까운 큐브끼리 열로 묶고 열 안을 y로 나눈다(왼쪽 1 + 오른쪽 위아래 2).
    /// 줄 먼저: y가 가까운 큐브끼리 줄로 묶고 줄 안을 x로 나눈다(위 2 + 아래 1).
    /// 맞는 정도는 큐브 중심과 그 창 칸 중심 사이 거리의 합이다. 같으면 열 먼저(예전 동작).
    /// </summary>
    private List<(CubeControl Cube, RectangleF Rect)> ComputeGrid()
    {
        var placed = _cubes.Where(c => IsOnPad(c) && c.AssignedHandle != IntPtr.Zero).ToList();
        if (placed.Count == 0) return new List<(CubeControl, RectangleF)>();

        var byColumns = SplitGrid(placed, XFrac, YFrac, columnsFirst: true);
        var byRows = SplitGrid(placed, YFrac, XFrac, columnsFirst: false);
        return Misfit(byRows) < Misfit(byColumns) - 1e-6 ? byRows : byColumns;
    }

    // outer 축으로 무리를 묶고(간격이 ColumnGapThreshold보다 크면 새 무리), 무리 안을 inner 축으로 나눈다
    private static List<(CubeControl Cube, RectangleF Rect)> SplitGrid(
        List<CubeControl> placed, Func<CubeControl, double> outer, Func<CubeControl, double> inner, bool columnsFirst)
    {
        var groups = new List<List<CubeControl>>();
        double? prev = null;
        foreach (var cube in placed.OrderBy(outer))
        {
            double v = outer(cube);
            if (groups.Count == 0 || v - prev!.Value > ColumnGapThreshold)
                groups.Add(new List<CubeControl>());
            groups[^1].Add(cube);
            prev = v;
        }

        var outerBounds = GenerateBoundaries(groups.Select(g => g.Average(outer)).ToList());
        var result = new List<(CubeControl, RectangleF)>();
        for (int i = 0; i < groups.Count; i++)
        {
            var cells = groups[i].OrderBy(inner).ToList();
            var innerBounds = GenerateBoundaries(cells.Select(inner).ToList());
            for (int j = 0; j < cells.Count; j++)
            {
                float o0 = (float)outerBounds[i], o1 = (float)outerBounds[i + 1];
                float n0 = (float)innerBounds[j], n1 = (float)innerBounds[j + 1];
                var rect = columnsFirst
                    ? new RectangleF(o0, n0, o1 - o0, n1 - n0)
                    : new RectangleF(n0, o0, n1 - n0, o1 - o0);
                result.Add((cells[j], rect));
            }
        }
        return result;
    }

    private double Misfit(List<(CubeControl Cube, RectangleF Rect)> grid) =>
        grid.Sum(g =>
        {
            double dx = XFrac(g.Cube) - (g.Rect.X + g.Rect.Width / 2.0);
            double dy = YFrac(g.Cube) - (g.Rect.Y + g.Rect.Height / 2.0);
            return Math.Sqrt(dx * dx + dy * dy);
        });

    private static bool TryGetInvisibleMargins(IntPtr hwnd, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        if (!GetWindowRect(hwnd, out RECT windowRect)) return false;
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frameRect, Marshal.SizeOf<RECT>()) != 0)
            return false;

        left = frameRect.Left - windowRect.Left;
        top = frameRect.Top - windowRect.Top;
        right = windowRect.Right - frameRect.Right;
        bottom = windowRect.Bottom - frameRect.Bottom;
        return true;
    }

    private void RecomputeLayout()
    {
        _pad.Invalidate();

        var grid = ComputeGrid();
        if (grid.Count == 0)
        {
            _statusLabel.Text = "패드가 비어 있습니다. 큐브를 패드 위로 올리고 창을 연결하세요.";
            return;
        }

        var work = Screen.FromControl(this).WorkingArea;
        var sb = new StringBuilder();

        foreach (var (cube, rect) in grid)
        {
            int x = work.Left + (int)(rect.X * work.Width);
            int y = work.Top + (int)(rect.Y * work.Height);
            int width = (int)(rect.Width * work.Width);
            int height = (int)(rect.Height * work.Height);

            // DWM이 창마다 그림자용 투명 여백을 두기 때문에, 좌표를 그대로 넣으면
            // 실제 보이는 테두리 사이에 틈이 생긴다. 그 여백만큼 보정해서 채운다.
            if (TryGetInvisibleMargins(cube.AssignedHandle, out int mLeft, out int mTop, out int mRight, out int mBottom))
            {
                x -= mLeft;
                y -= mTop;
                width += mLeft + mRight;
                height += mTop + mBottom;
            }

            SetWindowPos(cube.AssignedHandle, IntPtr.Zero, x, y, width, height,
                SWP_NOZORDER | SWP_NOACTIVATE);

            sb.Append($"큐브{cube.CubeIndex}: '{Truncate(cube.AssignedTitle, 12)}' {(int)(rect.Width * 100)}%×{(int)(rect.Height * 100)}%   ");
        }

        _statusLabel.Text = sb.ToString();
    }

    private void ResetAll()
    {
        for (int i = 0; i < _cubes.Count; i++)
        {
            var cube = _cubes[i];
            cube.AssignedHandle = IntPtr.Zero;
            cube.AssignedTitle = string.Empty;
            cube.Location = TraySlots[i];
            cube.RefreshLabel();
        }

        RecomputeLayout();
    }

    private void Pad_Paint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var bgBrush = new SolidBrush(Color.FromArgb(24, 26, 31)))
        using (var path = RoundedRect(new Rectangle(0, 0, _pad.Width - 1, _pad.Height - 1), 20))
        {
            g.FillPath(bgBrush, path);
            using var borderPen = new Pen(Color.FromArgb(70, 76, 90), 2);
            g.DrawPath(borderPen, path);
        }

        var grid = ComputeGrid();
        if (grid.Count == 0) return;

        using var dividerPen = new Pen(Color.FromArgb(90, 200, 200, 200), 1) { DashStyle = DashStyle.Dash };

        foreach (var (cube, rect) in grid)
        {
            float x = rect.X * _pad.Width;
            float y = rect.Y * _pad.Height;
            float w = Math.Max(1, rect.Width * _pad.Width);
            float h = Math.Max(1, rect.Height * _pad.Height);

            using var zoneBrush = new SolidBrush(Color.FromArgb(40, cube.CubeColor));
            g.FillRectangle(zoneBrush, x, y, w, h);
            g.DrawRectangle(dividerPen, x, y, w, h);
        }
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

    private List<(IntPtr Handle, string Title)> GetOpenWindows()
    {
        var result = new List<(IntPtr, string)>();

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == Handle || !IsWindowVisible(hwnd))
                return true;

            if ((GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0)
                return true;

            int len = GetWindowTextLength(hwnd);
            if (len == 0) return true;

            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            var title = sb.ToString();
            if (!string.IsNullOrWhiteSpace(title))
                result.Add((hwnd, title));

            return true;
        }, IntPtr.Zero);

        return result;
    }
}
