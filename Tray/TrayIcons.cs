using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

namespace UniversalPresence.Tray;

public enum TrayVisualState
{
    Idle,
    Playing,
    Paused,
    Error,
}

/// <summary>
/// Iconos de la bandeja dibujados en tiempo de ejecución (sin recursos binarios).
/// Variante transparente adaptativa al tema de Windows: colores claros/oscuros y
/// alto contraste, con fallback al contenedor oscuro si no se puede leer el tema.
/// </summary>
internal static class TrayIcons
{
    private static readonly int[] Sizes = { 16, 20, 24, 32 };
    private static readonly Dictionary<TrayVisualState, Icon> Cache = new();
    private static readonly object Gate = new();

    private static bool _highContrast;
    private static bool _lightTheme;
    private static bool _themeKnown;

    public static void RefreshTheme()
    {
        _highContrast = SystemInformation.HighContrast;
        _lightTheme = false;
        _themeKnown = false;

        if (_highContrast)
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("SystemUsesLightTheme");
            if (value is int i)
            {
                _lightTheme = i == 1;
                _themeKnown = true;
            }
            else if (value is string s && int.TryParse(s, out var n))
            {
                _lightTheme = n == 1;
                _themeKnown = true;
            }
        }
        catch
        {
            // Fallback silencioso al contenedor oscuro.
        }
    }

    public static void InvalidateCache()
    {
        lock (Gate)
        {
            foreach (var icon in Cache.Values)
            {
                try { icon.Dispose(); } catch { }
            }
            Cache.Clear();
        }
    }

    /// <summary>
    /// Icono principal multi-resolución embebido en el ejecutable (app.ico), para las
    /// ventanas. Cae al icono de bandeja si no puede extraerse.
    /// </summary>
    public static Icon GetApplicationIcon()
    {
        try
        {
            var extracted = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (extracted is not null)
            {
                return extracted;
            }
        }
        catch { }

        try
        {
            return new Icon(Application.ExecutablePath);
        }
        catch { }

        return new Icon(Get(TrayVisualState.Playing), SystemInformation.SmallIconSize);
    }

    public static Icon Get(TrayVisualState state)
    {
        lock (Gate)
        {
            if (!Cache.TryGetValue(state, out var icon))
            {
                icon = Create(state);
                Cache[state] = icon;
            }

            return icon;
        }
    }

    private static bool UseContainer => !_highContrast && !_themeKnown;

    private static Color Blue => _highContrast
        ? SystemColors.WindowText
        : (_lightTheme ? ColorTranslator.FromHtml("#0284C7") : ColorTranslator.FromHtml("#38BDF8"));

    private static Color Turquoise => _highContrast
        ? SystemColors.WindowText
        : (_lightTheme ? ColorTranslator.FromHtml("#0D9488") : ColorTranslator.FromHtml("#2DD4BF"));

    private static Color IdleColor => _highContrast
        ? SystemColors.WindowText
        : (_lightTheme ? ColorTranslator.FromHtml("#64748B") : ColorTranslator.FromHtml("#94A3B8"));

    private static Color PausedColor => _highContrast
        ? SystemColors.WindowText
        : (_lightTheme ? ColorTranslator.FromHtml("#B45309") : ColorTranslator.FromHtml("#FBBF24"));

    private static Color ErrorColor => _highContrast
        ? SystemColors.WindowText
        : (_lightTheme ? ColorTranslator.FromHtml("#DC2626") : ColorTranslator.FromHtml("#F87171"));

    private static Icon Create(TrayVisualState state)
    {
        RefreshTheme();
        var frames = Sizes.Select(size => (size, Png(size, state))).ToArray();
        var ico = BuildIco(frames);
        var size16 = SystemInformation.SmallIconSize;

        return new Icon(new MemoryStream(ico), new Size(size16.Width, size16.Height));
    }

    private static byte[] Png(int size, TrayVisualState state)
    {
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);

        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.Clear(Color.Transparent);

            if (UseContainer)
            {
                DrawContainer(graphics, size);
            }

            DrawState(graphics, size, state);
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static void DrawContainer(Graphics g, int size)
    {
        float scale = size / 64f;
        using var path = RoundedRect(new RectangleF(2 * scale, 2 * scale, 60 * scale, 60 * scale), 14 * scale);
        using var bg = new SolidBrush(ColorTranslator.FromHtml("#111827"));
        using var stroke = new Pen(ColorTranslator.FromHtml("#2A364B"), Math.Max(1f, 1.5f * scale));
        g.FillPath(bg, path);
        g.DrawPath(stroke, path);
    }

    private static void DrawState(Graphics g, int size, TrayVisualState state)
    {
        if (UseContainer)
        {
            // App-icon geometry scaled to size, fixed dark-theme colors.
            float s = size / 64f;
            Color blue = ColorTranslator.FromHtml("#38BDF8");
            Color turquoise = ColorTranslator.FromHtml("#2DD4BF");

            DrawBar(g, 12 * s, 24 * s, 8 * s, 24 * s, 4 * s, blue);
            DrawBar(g, 28 * s, 16 * s, 8 * s, 32 * s, 4 * s, blue);
            DrawBar(g, 44 * s, 32 * s, 8 * s, 16 * s, 4 * s, turquoise);
            DrawDot(g, 48 * s, 20 * s, 4 * s, turquoise);
            return;
        }

        float k = size / 32f;
        bool small = size <= 24;

        // Round bar coordinates for small sizes to avoid sub-pixel blur.
        Func<float, float> R = v => small ? (float)Math.Round(v) : v;

        switch (state)
        {
            case TrayVisualState.Playing:
                DrawBar(g, R(6 * k), R(12 * k), R(4 * k), R(13 * k), R(1.5f * k), Blue);
                DrawBar(g, R(14 * k), R(8 * k), R(4 * k), R(17 * k), R(1.5f * k), Blue);
                DrawBar(g, R(22 * k), R(16 * k), R(4 * k), R(9 * k), R(1.5f * k), Turquoise);
                DrawDot(g, 24 * k, 10 * k, 2 * k, Turquoise);
                break;
            case TrayVisualState.Idle:
                DrawBar(g, R(6 * k), R(18 * k), R(4 * k), R(7 * k), R(1.5f * k), IdleColor);
                DrawBar(g, R(14 * k), R(15 * k), R(4 * k), R(10 * k), R(1.5f * k), IdleColor);
                DrawBar(g, R(22 * k), R(19 * k), R(4 * k), R(6 * k), R(1.5f * k), IdleColor);
                DrawDot(g, 24 * k, 13 * k, 2 * k, IdleColor);
                break;
            case TrayVisualState.Paused:
                DrawBar(g, R(9 * k), R(8 * k), R(4.5f * k), R(16 * k), R(1.5f * k), PausedColor);
                DrawBar(g, R(18.5f * k), R(8 * k), R(4.5f * k), R(16 * k), R(1.5f * k), PausedColor);
                break;
            case TrayVisualState.Error:
                DrawBar(g, R(6 * k), R(14 * k), R(4 * k), R(11 * k), R(1.5f * k), ErrorColor);
                DrawBar(g, R(14 * k), R(8 * k), R(4 * k), R(12 * k), R(1.5f * k), ErrorColor);
                DrawBar(g, R(14 * k), R(22 * k), R(4 * k), R(3 * k), R(1.5f * k), ErrorColor);
                DrawBar(g, R(22 * k), R(16 * k), R(4 * k), R(9 * k), R(1.5f * k), ErrorColor);
                DrawDot(g, 24 * k, 10 * k, 2 * k, ErrorColor);
                break;
        }
    }

    private static void DrawBar(Graphics g, float x, float y, float w, float h, float radius, Color color)
    {
        if (w <= 0 || h <= 0) return;
        using var brush = new SolidBrush(color);
        using var path = RoundedRect(new RectangleF(x, y, w, h), Math.Min(radius, Math.Min(w, h) / 2f));
        g.FillPath(brush, path);
    }

    private static void DrawDot(Graphics g, float cx, float cy, float r, Color color)
    {
        using var brush = new SolidBrush(color);
        // Float coordinates keep the dot circular on small sizes.
        g.FillEllipse(brush, cx - r, cy - r, r * 2f, r * 2f);
    }

    private static GraphicsPath RoundedRect(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(rectangle);
            return path;
        }
        var diameter = radius * 2f;

        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        return path;
    }

    private static byte[] BuildIco((int Size, byte[] Png)[] frames)
    {
        using var stream = new MemoryStream();

        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)frames.Length);

            var offset = 6 + (16 * frames.Length);

            foreach (var (size, png) in frames)
            {
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(png.Length);
                writer.Write(offset);
                offset += png.Length;
            }

            foreach (var (_, png) in frames)
            {
                writer.Write(png);
            }
        }

        return stream.ToArray();
    }
}
