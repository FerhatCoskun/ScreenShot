using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var ctx = new AppContext();
        Application.Run(ctx);
    }
}

public class AppContext : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly GlobalHotkey _hotkey;

    public AppContext()
    {
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = "SnipApp - Ctrl+Shift+S"
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Ekran Alıntısı (Ctrl+Shift+S)", null, (s, e) => StartSnip());
        menu.Items.Add("Çıkış", null, (s, e) => ExitThread());
        _tray.ContextMenuStrip = menu;

        _hotkey = new GlobalHotkey(Modifiers.Control | Modifiers.Shift, Keys.S);
        _hotkey.HotkeyPressed += (_, __) => StartSnip();
        _hotkey.Register();
    }

    protected override void ExitThreadCore()
    {
        _hotkey.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }

    private void StartSnip()
    {
        using var snip = new SnipOverlayForm();
        if (snip.ShowDialog() == DialogResult.OK)
        {
            // DialogResult.OK means either a copy or a save was successful
            var bmp = snip.CapturedBitmap;
            if (bmp != null)
            {
                // This part of the logic is now handled within the SnipOverlayForm based on button clicks
                // The form returns DialogResult.OK if a successful action was taken.
                // You no longer need to check for the bitmap here, as the form handles it.
                // The form's buttons will trigger the copy and save logic and then close.
                // The CapturedBitmap property will hold the image if needed for other logic here.
                // But for the current flow, the work is done within the form.
            }
        }
    }
}

[Flags]
public enum Modifiers : uint { None = 0, Alt = 1, Control = 2, Shift = 4, Win = 8 }

public sealed class GlobalHotkey : NativeWindow, IDisposable
{
    private static int _idCounter = 0xA11CE;
    private readonly int _id;
    private readonly Modifiers _mods;
    private readonly Keys _key;
    public event EventHandler? HotkeyPressed;

    public GlobalHotkey(Modifiers mods, Keys key)
    {
        _mods = mods; _key = key; _id = _idCounter++;
        CreateHandle(new CreateParams());
    }

    public void Register()
    {
        if (!RegisterHotKey(Handle, _id, (uint)_mods, (uint)_key))
            throw new InvalidOperationException("Global hotkey kaydedilemedi.");
    }

    public void Unregister()
    {
        try { UnregisterHotKey(Handle, _id); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_HOTKEY = 0x0312;
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == _id)
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
        GC.SuppressFinalize(this);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

public class SnipOverlayForm : Form
{
    private bool _dragging;
    private bool _resizing;
    private Point _start;
    private Rectangle _selection;
    private Bitmap? _captured;
    private ResizeHandle _activeHandle;
    private Point _resizeStart;
    private Rectangle _originalSelection;
    private readonly Button _copyButton;
    private readonly Button _saveButton;

    public Bitmap? CapturedBitmap => _captured;

    private enum ResizeHandle
    {
        None, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left
    }

    public SnipOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        ShowInTaskbar = false;
        KeyPreview = true;

        var bounds = GetVirtualScreenBounds();
        Bounds = bounds;
        BackColor = Color.Black;
        Opacity = 0.2;
        Cursor = Cursors.Cross;




        _copyButton = new Button
        {
            Text = "Kopyala",
            Visible = false,
            UseVisualStyleBackColor = true,
            BackColor = Color.FromArgb(180, 255, 255, 255), // Yarı şeffaf beyaz
            ForeColor = Color.Black,
            Font = new Font(this.Font, FontStyle.Bold),

            AutoSize = true,
            FlatStyle = FlatStyle.Flat,

        };
        _copyButton.FlatAppearance.BorderSize = 0;
        _copyButton.MouseEnter += (s, e) => _copyButton.BackColor = Color.FromArgb(220, 255, 255, 255);
        _copyButton.MouseLeave += (s, e) => _copyButton.BackColor = Color.FromArgb(180, 255, 255, 255);

        _copyButton.Click += (s, e) =>
        {
            if (CaptureScreenRegion())
            {
                Clipboard.SetImage(_captured);
                DialogResult = DialogResult.OK;
                Close();
            }
        };

        _saveButton = new Button
        {
            Text = "Kaydet",
            Visible = false,
            UseVisualStyleBackColor = true,
            BackColor = Color.FromArgb(180, 255, 255, 255), // Yarı şeffaf beyaz
            ForeColor = Color.Black,
            Font = new Font(this.Font, FontStyle.Bold),
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
        };
        _saveButton.Click += (s, e) =>
        {
            // CaptureScreenRegion metodu, ekranı başarıyla yakaladıysa true döner.
            if (CaptureScreenRegion())
            {
                // Ekran yakalama işlemi başarılıysa, kullanıcıya nereye kaydedeceğini sorarız.
                using (var sfd = new SaveFileDialog())
                {
                    // SaveFileDialog için varsayılan değerleri belirliyoruz.
                    sfd.Filter = "PNG Image|*.png|JPEG Image|*.jpg|Bitmap Image|*.bmp";
                    sfd.FileName = "Ekran Resmi  " +DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    sfd.InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Snips");

                    // Kullanıcı Kaydet butonuna basarsa
                    if (sfd.ShowDialog() == DialogResult.OK)
                    {
                        // Kullanıcının seçtiği yola ekran görüntüsünü kaydederiz.
                        _captured.Save(sfd.FileName);
                        // Uygulama işleminin bittiğini ve formun kapanabileceğini belirtiriz.
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    else
                    {
                        // Eğer kullanıcı iptal ederse, form hala açıktır,
                        // böylece yeni bir işlem yapabilir.
                        // captured bitmap'i temizlemek iyi bir pratik olabilir.
                        _captured?.Dispose();
                        _captured = null;
                    }
                }
            }
        };

        _copyButton.AutoSize = true;
        _saveButton.AutoSize = true;

        Controls.Add(_copyButton);
        Controls.Add(_saveButton);

        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
        KeyDown += OnKeyDown;
        Paint += OnPaint;
    }

    private static Rectangle GetVirtualScreenBounds()
    {
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach (var s in Screen.AllScreens)
        {
            left = Math.Min(left, s.Bounds.Left);
            top = Math.Min(top, s.Bounds.Top);
            right = Math.Max(right, s.Bounds.Right);
            bottom = Math.Max(bottom, s.Bounds.Bottom);
        }
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    private void OnMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (_selection.Width > 0 && _selection.Height > 0)
        {
            var screenPoint = PointToScreen(e.Location);
            _activeHandle = GetResizeHandle(screenPoint);
            if (_activeHandle != ResizeHandle.None)
            {
                _resizing = true;
                _resizeStart = screenPoint;
                _originalSelection = _selection;
                return;
            }
        }

        _dragging = true;
        _start = PointToScreen(e.Location);
        _selection = new Rectangle(_start, Size.Empty);
        Invalidate();
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        var curr = PointToScreen(e.Location);

        if (_resizing)
        {
            _selection = AdjustSelection(curr);
            UpdateButtonsPosition();
            Invalidate();
            return;
        }

        if (_dragging)
        {
            _selection = MakeRect(_start, curr);
            UpdateButtonsPosition();
            Invalidate();
            return;
        }

        if (_selection.Width > 0 && _selection.Height > 0)
        {
            var handle = GetResizeHandle(curr);
            Cursor = GetCursorForHandle(handle);
        }
        else
        {
            Cursor = Cursors.Cross;
        }
    }

    private void OnMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _dragging = false;
        _resizing = false;
        _activeHandle = ResizeHandle.None;
        UpdateButtonsVisibility();
        Invalidate();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    private bool CaptureScreenRegion()
    {
        if (_selection.Width <= 0 || _selection.Height <= 0) return false;

        // Temporarily hide the form to not capture the overlay
        Hide();
        // The form must be hidden before the screenshot is taken
        // and its position and size (bounds) must be used.
        _captured = new Bitmap(_selection.Width, _selection.Height);
        using (var g = Graphics.FromImage(_captured))
        {
            g.CopyFromScreen(_selection.Location, Point.Empty, _selection.Size);
        }

        // You could show it again after capturing if you need to, but since we're closing right after, it's not necessary.
        return true;
    }

    private void OnPaint(object? sender, PaintEventArgs e)
    {
        using var pen = new Pen(Color.White, 2) { DashStyle = DashStyle.Solid };
        using var fill = new SolidBrush(Color.FromArgb(50, Color.Black));
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var r = _selection;
        if (r.Width > 0 && r.Height > 0)
        {
            using (var region = new Region(ClientRectangle))
            {
                var relative = ScreenToClientRect(r);
                region.Exclude(relative);
                g.FillRegion(fill, region);
                g.DrawRectangle(pen, relative);

                // Draw resize handles
                DrawResizeHandles(g, relative);

                // Size label
                var label = $"{r.Width} x {r.Height}";
                var size = g.MeasureString(label, SystemFonts.CaptionFont);
                var labelRect = new Rectangle(relative.Right - (int)size.Width - 8, relative.Bottom + 8, (int)size.Width + 6, (int)size.Height + 4);
                using var bg = new SolidBrush(Color.FromArgb(180, 0, 0, 0));
                using var fg = new SolidBrush(Color.White);
                g.FillRectangle(bg, labelRect);
                g.DrawString(label, SystemFonts.CaptionFont, fg, labelRect.Location);
            }
        }
        else
        {
            g.FillRectangle(fill, ClientRectangle);
        }
    }

    private void DrawResizeHandles(Graphics g, Rectangle rect)
    {
        const int handleSize = 8;
        using var handleBrush = new SolidBrush(Color.White);
        var handles = new[]
        {
            new Rectangle(rect.Left - handleSize / 2, rect.Top - handleSize / 2, handleSize, handleSize), // TopLeft
            new Rectangle(rect.Left + rect.Width / 2 - handleSize / 2, rect.Top - handleSize / 2, handleSize, handleSize), // Top
            new Rectangle(rect.Right - handleSize / 2, rect.Top - handleSize / 2, handleSize, handleSize), // TopRight
            new Rectangle(rect.Right - handleSize / 2, rect.Top + rect.Height / 2 - handleSize / 2, handleSize, handleSize), // Right
            new Rectangle(rect.Right - handleSize / 2, rect.Bottom - handleSize / 2, handleSize, handleSize), // BottomRight
            new Rectangle(rect.Left + rect.Width / 2 - handleSize / 2, rect.Bottom - handleSize / 2, handleSize, handleSize), // Bottom
            new Rectangle(rect.Left - handleSize / 2, rect.Bottom - handleSize / 2, handleSize, handleSize), // BottomLeft
            new Rectangle(rect.Left - handleSize / 2, rect.Top + rect.Height / 2 - handleSize / 2, handleSize, handleSize) // Left
        };

        foreach (var handle in handles)
        {
            g.FillRectangle(handleBrush, handle);
        }
    }

    private void UpdateButtonsPosition()
    {
        if (_selection.Width > 0 && _selection.Height > 0)
        {
            var relative = ScreenToClientRect(_selection);
            int buttonMargin = 10;
            _copyButton.Location = new Point(relative.Right - _copyButton.Width, relative.Bottom + buttonMargin);
            _saveButton.Location = new Point(_copyButton.Left - _saveButton.Width - buttonMargin, relative.Bottom + buttonMargin);
        }
    }

    private void UpdateButtonsVisibility()
    {
        bool isSelectionMade = _selection.Width > 0 && _selection.Height > 0;
        _copyButton.Visible = isSelectionMade;
        _saveButton.Visible = isSelectionMade;
    }

    private ResizeHandle GetResizeHandle(Point screenPoint)
    {
        const int handleSize = 8;
        var rect = _selection;
        var handles = new[]
        {
            (Handle: ResizeHandle.TopLeft, Rect: new Rectangle(rect.Left - handleSize / 2, rect.Top - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.Top, Rect: new Rectangle(rect.Left + rect.Width / 2 - handleSize / 2, rect.Top - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.TopRight, Rect: new Rectangle(rect.Right - handleSize / 2, rect.Top - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.Right, Rect: new Rectangle(rect.Right - handleSize / 2, rect.Top + rect.Height / 2 - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.BottomRight, Rect: new Rectangle(rect.Right - handleSize / 2, rect.Bottom - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.Bottom, Rect: new Rectangle(rect.Left + rect.Width / 2 - handleSize / 2, rect.Bottom - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.BottomLeft, Rect: new Rectangle(rect.Left - handleSize / 2, rect.Bottom - handleSize / 2, handleSize, handleSize)),
            (Handle: ResizeHandle.Left, Rect: new Rectangle(rect.Left - handleSize / 2, rect.Top + rect.Height / 2 - handleSize / 2, handleSize, handleSize))
        };

        foreach (var (handle, handleRect) in handles)
        {
            if (handleRect.Contains(screenPoint))
                return handle;
        }
        return ResizeHandle.None;
    }

    private Cursor GetCursorForHandle(ResizeHandle handle)
    {
        return handle switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => Cursors.SizeNWSE,
            ResizeHandle.TopRight or ResizeHandle.BottomLeft => Cursors.SizeNESW,
            ResizeHandle.Top or ResizeHandle.Bottom => Cursors.SizeNS,
            ResizeHandle.Left or ResizeHandle.Right => Cursors.SizeWE,
            _ => Cursors.Cross
        };
    }

    private Rectangle AdjustSelection(Point current)
    {
        var rect = _originalSelection;
        int dx = current.X - _resizeStart.X;
        int dy = current.Y - _resizeStart.Y;

        switch (_activeHandle)
        {
            case ResizeHandle.TopLeft:
                rect.X += dx;
                rect.Y += dy;
                rect.Width -= dx;
                rect.Height -= dy;
                break;
            case ResizeHandle.Top:
                rect.Y += dy;
                rect.Height -= dy;
                break;
            case ResizeHandle.TopRight:
                rect.Y += dy;
                rect.Width += dx;
                rect.Height -= dy;
                break;
            case ResizeHandle.Right:
                rect.Width += dx;
                break;
            case ResizeHandle.BottomRight:
                rect.Width += dx;
                rect.Height += dy;
                break;
            case ResizeHandle.Bottom:
                rect.Height += dy;
                break;
            case ResizeHandle.BottomLeft:
                rect.X += dx;
                rect.Width -= dx;
                rect.Height += dy;
                break;
            case ResizeHandle.Left:
                rect.X += dx;
                rect.Width -= dx;
                break;
        }

        // Ensure minimum size and normalize rectangle
        if (rect.Width < 2) rect.Width = 2;
        if (rect.Height < 2) rect.Height = 2;
        if (rect.Width < 0)
        {
            rect.X += rect.Width;
            rect.Width = -rect.Width;
        }
        if (rect.Height < 0)
        {
            rect.Y += rect.Height;
            rect.Height = -rect.Height;
        }
        return rect;
    }

    private static Rectangle MakeRect(Point a, Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int w = Math.Abs(a.X - b.X);
        int h = Math.Abs(a.Y - b.Y);
        return new Rectangle(x, y, w, h);
    }

    private Rectangle ScreenToClientRect(Rectangle screenRect)
    {
        var tl = PointToClient(screenRect.Location);
        return new Rectangle(tl, screenRect.Size);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
            return cp;
        }
    }
}