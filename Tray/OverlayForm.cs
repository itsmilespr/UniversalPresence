using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using UniversalPresence.Configuration;
using UniversalPresence.Core;
using UniversalPresence.Discord;
using UniversalPresence.Localization;
using UniversalPresence.Media;

namespace UniversalPresence.Tray;

/// <summary>
/// Ventana flotante «now playing» en una esquina de la pantalla: muestra la carátula,
/// título, artista/reproductor y barra de progreso en una tarjeta redondeada y arrastrable.
/// </summary>
public sealed class OverlayForm : Form
{
    private readonly PresenceEngine _engine;
    private readonly AppOptions _options;

    private ThemePalette.Palette _palette;
    private Image? _coverImage;
    private string _coverPath = "";
    private string _titleText = "Universal Presence";
    private string _subtitleText = "";
    private double _progress;
    private bool _playing;
    private bool _discordConnected;

    private bool _dragging;
    private Point _dragOffset;

    public OverlayForm(PresenceEngine engine, AppOptions options)
    {
        _engine = engine;
        _options = options;
        _palette = ThemePalette.For(options.DarkMode);

        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new Size(348, 74);
        BackColor = _palette.CardBg;
        Opacity = 0.94;
        Cursor = Cursors.SizeAll;

        ThemePalette.ApplyRounded(this, 14);

        var screen = Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault();
        if (screen is not null)
        {
            // Cuando la barra de tareas se oculta automáticamente, WorkingArea cubre toda la
            // pantalla y el overlay quedaría encima del reloj al deslizarse la barra. Se reserva
            // el alto de la barra (o un margen prudente si no se puede detectar) en ese caso.
            var area = screen.WorkingArea;
            if (IsTaskbarAutoHide())
            {
                var taskbarHeight = screen.Bounds.Height - area.Height;
                if (taskbarHeight <= 0)
                {
                    taskbarHeight = 48;
                }
                area = new Rectangle(area.X, area.Y, area.Width, area.Height - taskbarHeight);
            }

            Location = new Point(
                area.Right - Width - 16,
                area.Bottom - Height - 16);
        }

        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragOffset = e.Location;
        };
        MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var current = PointToScreen(e.Location);
            Location = new Point(current.X - _dragOffset.X, current.Y - _dragOffset.Y);
        };
        MouseUp += (_, _) => _dragging = false;

        _engine.Updated += RefreshOverlay;
        RefreshOverlay();
    }

    public void RefreshTheme()
    {
        if (IsDisposed) return;
        _palette = ThemePalette.For(_options.DarkMode);
        BackColor = _palette.CardBg;
        Invalidate();
    }

    private void RefreshOverlay()
    {
        if (IsDisposed) return;

        try
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(RefreshOverlay));
                return;
            }

            _palette = ThemePalette.For(_options.DarkMode);
            BackColor = _palette.CardBg;
            _discordConnected = _engine.DiscordState == DiscordConnectionState.Connected;

            var snap = _engine.LastSnapshot;
            var strings = UiStrings.For(_options.Language);
            var presence = PresenceText.For(_options.Language);

            if (snap is { IsActive: true })
            {
                _titleText = string.IsNullOrWhiteSpace(snap.Title) ? "Universal Presence" : snap.Title;
                var artist = snap.DisplayArtist;
                var player = snap.PlayerName;
                _subtitleText = !string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(player)
                    ? $"{artist} · {player}"
                    : (!string.IsNullOrWhiteSpace(artist) ? artist : player);

                _playing = snap.Status == PlaybackState.Playing;
                _progress = snap.Duration > TimeSpan.Zero
                    ? Math.Clamp(snap.Position.TotalMilliseconds / snap.Duration.TotalMilliseconds, 0, 1)
                    : 0;

                UpdateCover(snap.Artwork?.FilePath);
            }
            else
            {
                _titleText = "Universal Presence";
                _subtitleText = _engine.Paused ? presence.Paused : strings["TrackUnknown"];
                _playing = false;
                _progress = 0;
                UpdateCover(null);
            }

            Invalidate();
        }
        catch
        {
            // Ignorar si la ventana se está cerrando.
        }
    }

    private void UpdateCover(string? filePath)
    {
        var next = string.IsNullOrWhiteSpace(filePath) ? "" : filePath;
        if (string.Equals(_coverPath, next, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _coverPath = next;
        var previous = _coverImage;
        _coverImage = null;
        previous?.Dispose();

        if (next.Length == 0 || !File.Exists(next))
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(next);
            using var loaded = Image.FromStream(stream);
            _coverImage = new Bitmap(loaded);
        }
        catch
        {
            _coverImage = null;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        // Fondo y borde suave de la tarjeta flotante.
        using (var cardPath = ThemePalette.RoundedPath(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f))
        using (var bg = new SolidBrush(_palette.CardBg))
        using (var border = new Pen(_palette.BorderColor, 1f))
        {
            g.FillPath(bg, cardPath);
            g.DrawPath(border, cardPath);
        }

        // Miniatura de la portada (o icono con degradado de la app si no hay imagen).
        var artRect = new RectangleF(12, 11, 48, 48);
        using (var artPath = ThemePalette.RoundedPath(artRect, 9f))
        {
            g.SetClip(artPath);
            if (_coverImage is not null)
            {
                g.DrawImage(_coverImage, artRect);
            }
            else
            {
                using var artBrush = new LinearGradientBrush(
                    artRect,
                    _palette.Accent,
                    ControlPaint.Dark(_palette.Accent, 0.25f),
                    45f);
                g.FillRectangle(artBrush, artRect);

                using var noteFont = new Font("Segoe UI Symbol", 17f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var noteBrush = new SolidBrush(Color.White);
                using var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                };
                g.DrawString("\u266A", noteFont, noteBrush, artRect, sf);
            }
            g.ResetClip();
        }

        // Indicador discreto de conexión con Discord arriba a la derecha.
        var dotColor = _discordConnected
            ? (_playing ? _palette.SuccessColor : _palette.Accent)
            : _palette.MutedColor;
        using (var dotBrush = new SolidBrush(dotColor))
        {
            g.FillEllipse(dotBrush, Width - 18, 13, 7, 7);
        }

        // Título y subtítulo con recorte limpio.
        var textLeft = 70;
        var textWidth = Width - textLeft - 24;
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        using (var titleFont = new Font("Segoe UI Semibold", 9.75f, FontStyle.Regular, GraphicsUnit.Point))
        {
            TextRenderer.DrawText(
                g,
                _titleText,
                titleFont,
                new Rectangle(textLeft, 13, textWidth, 21),
                _palette.TextColor,
                flags);
        }

        using (var subFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
        {
            TextRenderer.DrawText(
                g,
                _subtitleText,
                subFont,
                new Rectangle(textLeft, 36, textWidth, 18),
                _palette.MutedColor,
                flags);
        }

        // Barra de progreso fina en la parte inferior.
        var trackRect = new RectangleF(70, Height - 11, Width - 84, 3);
        using (var trackPath = ThemePalette.RoundedPath(trackRect, 1.5f))
        using (var trackBg = new SolidBrush(_palette.BorderColor))
        {
            g.FillPath(trackBg, trackPath);
        }

        if (_progress > 0.01)
        {
            var fillWidth = Math.Max(4f, (float)(trackRect.Width * _progress));
            var fillRect = new RectangleF(trackRect.X, trackRect.Y, fillWidth, trackRect.Height);
            using var fillPath = ThemePalette.RoundedPath(fillRect, 1.5f);
            using var fillBrush = new SolidBrush(_palette.Accent);
            g.FillPath(fillBrush, fillPath);
        }
    }

    /// <summary>
    /// Detecta si la barra de tareas de Windows está configurada para ocultarse
    /// automáticamente. Usa SHAppBarMessage (shell32) para leer el estado global del appbar.
    /// Si la llamada falla, se asume que no se oculta (comportamiento anterior).
    /// </summary>
    private static bool IsTaskbarAutoHide()
    {
        try
        {
            const uint abmGetState = 4;
            const int absAutoHide = 1;

            var data = new APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            };

            var state = SHAppBarMessage(abmGetState, ref data);
            return (state & absAutoHide) != 0;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public int lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [DllImport("shell32.dll")]
    private static extern uint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _engine.Updated -= RefreshOverlay;
            _coverImage?.Dispose();
            _coverImage = null;
        }

        base.Dispose(disposing);
    }
}
