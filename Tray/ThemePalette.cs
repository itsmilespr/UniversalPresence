using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

namespace UniversalPresence.Tray;

/// <summary>
/// Paleta y primitivos visuales compartidos por todas las ventanas de la bandeja para que
/// Ajustes, Estadísticas, el Visor de registro, el Asistente inicial, el Overlay y el menú
/// contextual hablen el mismo idioma visual en modo claro y oscuro.
/// </summary>
internal static class ThemePalette
{
    private static readonly ConditionalWeakTable<Control, object?> RoundedControls = new();

    internal sealed record Palette(
        Color Accent,
        Color AccentSoft,
        Color PageBg,
        Color NavBg,
        Color CardBg,
        Color BorderColor,
        Color TextColor,
        Color MutedColor,
        Color FieldBg,
        Color SuccessColor,
        Color WarningColor,
        Color ErrorColor,
        bool IsDark);

    public static Palette For(bool dark)
    {
        if (SystemInformation.HighContrast)
        {
            return new Palette(
                Accent: SystemColors.Highlight,
                AccentSoft: SystemColors.Control,
                PageBg: SystemColors.Window,
                NavBg: SystemColors.Control,
                CardBg: SystemColors.Window,
                BorderColor: SystemColors.ControlDark,
                TextColor: SystemColors.WindowText,
                MutedColor: SystemColors.WindowText,
                FieldBg: SystemColors.Window,
                SuccessColor: SystemColors.Highlight,
                WarningColor: SystemColors.Highlight,
                ErrorColor: SystemColors.Highlight,
                IsDark: false);
        }

        if (dark)
        {
            return new Palette(
                Accent: Color.FromArgb(122, 135, 255),
                AccentSoft: Color.FromArgb(46, 51, 78),
                PageBg: Color.FromArgb(23, 25, 31),
                NavBg: Color.FromArgb(28, 30, 37),
                CardBg: Color.FromArgb(33, 36, 43),
                BorderColor: Color.FromArgb(52, 56, 68),
                TextColor: Color.FromArgb(232, 234, 240),
                MutedColor: Color.FromArgb(150, 156, 170),
                FieldBg: Color.FromArgb(40, 43, 52),
                SuccessColor: Color.FromArgb(110, 231, 183),
                WarningColor: Color.FromArgb(251, 191, 36),
                ErrorColor: Color.FromArgb(248, 113, 113),
                IsDark: true);
        }

        return new Palette(
            Accent: Color.FromArgb(88, 101, 242),
            AccentSoft: Color.FromArgb(238, 240, 255),
            PageBg: Color.FromArgb(246, 247, 251),
            NavBg: Color.FromArgb(251, 252, 255),
            CardBg: Color.White,
            BorderColor: Color.FromArgb(226, 230, 238),
            TextColor: Color.FromArgb(28, 32, 40),
            MutedColor: Color.FromArgb(112, 120, 134),
            FieldBg: Color.White,
            SuccessColor: Color.FromArgb(22, 163, 74),
            WarningColor: Color.FromArgb(180, 105, 0),
            ErrorColor: Color.FromArgb(185, 28, 28),
            IsDark: false);
    }

    /// <summary>Cabecera con degradado del acento y un halo suave.</summary>
    public static void PaintHeader(Graphics graphics, Rectangle bounds, Color accent)
    {
        if (SystemInformation.HighContrast || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new LinearGradientBrush(bounds, accent, ControlPaint.Dark(accent, 0.22f), 0f);
        graphics.FillRectangle(brush, bounds);

        using var glow = new SolidBrush(Color.FromArgb(26, 255, 255, 255));
        graphics.FillEllipse(glow, bounds.Width - 260, -110, 300, 240);
    }

    /// <summary>Tarjeta redondeada con borde sutil.</summary>
    public static void PaintCard(Graphics graphics, Size size, Color cardBg, Color borderColor, float radius = 14f)
    {
        if (size.Width <= 2 || size.Height <= 2)
        {
            return;
        }

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundedPath(new RectangleF(0.5f, 0.5f, size.Width - 1f, size.Height - 1f), radius);
        using var fill = new SolidBrush(cardBg);
        graphics.FillPath(fill, path);
        using var pen = new Pen(borderColor);
        graphics.DrawPath(pen, path);
    }

    public static void PaintDivider(Graphics graphics, int width, Color borderColor)
    {
        if (SystemInformation.HighContrast || width <= 0)
        {
            return;
        }

        using var pen = new Pen(borderColor);
        graphics.DrawLine(pen, 0, 0, width, 0);
    }

    public static void StyleButton(Button button, Palette palette, bool primary = false)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.Cursor = Cursors.Hand;

        if (primary)
        {
            button.BackColor = palette.Accent;
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = ControlPaint.Light(palette.Accent, 0.18f);
        }
        else
        {
            button.BackColor = palette.CardBg;
            button.ForeColor = palette.TextColor;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = palette.BorderColor;
            button.FlatAppearance.MouseOverBackColor = palette.AccentSoft;
        }

        ApplyRounded(button, 8);
    }

    /// <summary>Esquinas redondeadas que se actualizan solas al cambiar el tamaño del control.</summary>
    public static void ApplyRounded(Control control, int radius)
    {
        if (radius <= 0 || RoundedControls.TryGetValue(control, out _))
        {
            return;
        }

        RoundedControls.Add(control, null);

        void Update()
        {
            if (control.IsDisposed || control.Width <= 0 || control.Height <= 0)
            {
                return;
            }

            using var path = RoundedPath(new RectangleF(0, 0, control.Width, control.Height), radius);
            var previous = control.Region;
            control.Region = new Region(path);
            previous?.Dispose();
        }

        Update();
        control.SizeChanged += (_, _) => Update();
    }

    public static GraphicsPath RoundedPath(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2f, Math.Min(rectangle.Width, rectangle.Height));
        if (diameter <= 0.5f)
        {
            path.AddRectangle(rectangle);
            return path;
        }

        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static ToolStripRenderer CreateMenuRenderer(bool dark) =>
        new TrayMenuRenderer(For(dark));

    private sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly Palette _palette;

        public TrayMenuRenderer(Palette palette) : base(new TrayColorTable(palette))
        {
            _palette = palette;
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled)
            {
                e.TextColor = _palette.MutedColor;
            }
            else if (e.Item.Selected)
            {
                e.TextColor = _palette.IsDark ? Color.White : _palette.Accent;
            }
            else
            {
                e.TextColor = _palette.TextColor;
            }

            base.OnRenderItemText(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            if (!e.Item.Selected || !e.Item.Enabled)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedPath(rect, 6f);
            using var fill = new SolidBrush(_palette.AccentSoft);
            e.Graphics.FillPath(fill, path);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var y = e.Item.Height / 2;
            using var pen = new Pen(_palette.BorderColor);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }
    }

    private sealed class TrayColorTable : ProfessionalColorTable
    {
        private readonly Palette _p;

        public TrayColorTable(Palette palette) => _p = palette;

        public override Color MenuBorder => _p.BorderColor;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _p.AccentSoft;
        public override Color ToolStripDropDownBackground => _p.CardBg;
        public override Color ImageMarginGradientBegin => _p.CardBg;
        public override Color ImageMarginGradientMiddle => _p.CardBg;
        public override Color ImageMarginGradientEnd => _p.CardBg;
        public override Color SeparatorDark => _p.BorderColor;
        public override Color SeparatorLight => _p.BorderColor;
        public override Color CheckBackground => _p.AccentSoft;
        public override Color CheckSelectedBackground => _p.AccentSoft;
        public override Color CheckPressedBackground => _p.AccentSoft;
    }
}
