using Balls4.Backrooms.Scene;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms;

/// <summary>
/// Главная форма — тонкая оболочка над HorrorScene.
/// Отвечает только за инициализацию GL-контрола, проекцию и перенаправление событий.
/// </summary>
public partial class MainForm : Form
{
    private readonly HorrorScene _scene = new();
    private bool _cursorCaptured;
    private bool _fullscreen;

    public MainForm()
    {
        InitializeComponent();
        KeyPreview = true;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F11)
            {
                ToggleFullscreen();
                return;
            }

            _scene.HandleKeyDown(e);
        };
        KeyUp += (_, e) => _scene.HandleKeyUp(e);

        glControl.MouseWheel += (_, e) => _scene.HandleMouseWheel(e);

        // Клик захватывает курсор
        glControl.Click += (_, _) => CaptureCursor();

        // Потеря фокуса формой — отпускаем курсор
        Deactivate += (_, _) => ReleaseCursor();

        // Обычный MouseMove — если курсор захвачен, считаем delta через Cursor.Position
        glControl.MouseMove += OnMouseMove;

        Load += (_, _) =>
        {
            // Полноэкранный по умолчанию
            ToggleFullscreen();
            // Непрерывный рендер
            Application.Idle += OnApplicationIdle;
        };
    }

    // ── Захват курсора ─────────────────────────────────────────────────────

    private void CaptureCursor()
    {
        if (_cursorCaptured) return;
        _cursorCaptured = true;
        CursorHide();
        CenterCursorToControl();
    }

    private void ReleaseCursor()
    {
        if (!_cursorCaptured) return;
        _cursorCaptured = false;
        CursorShow();
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_cursorCaptured) return;

        var ctrl = glControl;
        var center = ctrl.PointToScreen(new Point(ctrl.Width / 2, ctrl.Height / 2));
        var cur = Cursor.Position;
        int dx = cur.X - center.X;
        int dy = cur.Y - center.Y;

        if (dx == 0 && dy == 0) return;

        _scene.HandleMouseDelta(dx, dy);
        Cursor.Position = center;
    }

    // ── Полноэкранный режим ────────────────────────────────────────────────

    private void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _fullscreen = true;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            _fullscreen = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal;
        }

        // Перехватываем фокус после переключения
        glControl.Focus();
        CaptureCursor();
    }

    // ── Cursor helpers ─────────────────────────────────────────────────────

    private void CursorHide()
    {
        glControl.Cursor = Cursors.Default;
        Cursor.Hide();
    }

    private void CursorShow() => Cursor.Show();

    private void CenterCursorToControl()
    {
        var center = glControl.PointToScreen(
            new Point(glControl.Width / 2, glControl.Height / 2));
        Cursor.Position = center;
    }

    // ── Render loop ────────────────────────────────────────────────────────

    private void OnApplicationIdle(object? sender, EventArgs e)
    {
        glControl.Invalidate();
    }

    // ── OpenGL события ─────────────────────────────────────────────────────

    private void OnGLControlLoad(object? sender, EventArgs e)
    {
        _scene.Initialize();
        Text = _scene.TitleInfo;
    }

    private void OnGLControlResize(object? sender, EventArgs e)
    {
        int w = glControl.Width;
        int h = Math.Max(glControl.Height, 1);
        float aspect = (float)w / h;

        GL.Viewport(0, 0, w, h);
        GL.MatrixMode(MatrixMode.Projection);
        GL.LoadIdentity();
        var proj = Matrix4.CreatePerspectiveFieldOfView(
            MathHelper.DegreesToRadians(65f), aspect, 0.1f, 2000f);
        GL.MultMatrix(ref proj);
        GL.MatrixMode(MatrixMode.Modelview);
    }

    private void OnGLControlPaint(object? sender, PaintEventArgs e)
    {
        _scene.Update();
        _scene.Render();
        glControl.SwapBuffers();
    }
}