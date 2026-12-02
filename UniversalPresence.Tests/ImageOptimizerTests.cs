using System.Drawing;
using System.Drawing.Imaging;
using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

/// <summary>
/// Regresiones del optimizador de carátulas: antes se pintaba siempre un lienzo de 24 bpp
/// con fondo blanco y, cuando el PNG resultaba más pequeño que el JPEG, se subía un «PNG»
/// sin alfa: los logos con transparencia acababan con fondo blanco.
/// </summary>
public sealed class ImageOptimizerTests
{
    [Fact]
    public void TransparentPngKeepsItsAlpha()
    {
        using var source = new Bitmap(1400, 1400, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(source))
        {
            graphics.Clear(Color.Transparent);
            graphics.FillEllipse(Brushes.Red, 100, 100, 600, 600);
        }

        byte[] original;
        using (var raw = new MemoryStream())
        {
            source.Save(raw, ImageFormat.Png);
            original = raw.ToArray();
        }

        var prepared = ImageOptimizer.Prepare(original, "image/png", "cover.png");

        Assert.True(prepared.Changed);
        Assert.Equal("image/png", prepared.ContentType);

        using var result = Image.FromStream(new MemoryStream(prepared.Bytes));
        Assert.True(Image.IsAlphaPixelFormat(result.PixelFormat));

        using var check = new Bitmap(result);

        // Fuera del círculo la carátula sigue transparente y dentro conserva el rojo.
        Assert.Equal(0, check.GetPixel(check.Width - 1, check.Height - 1).A);

        var inside = check.GetPixel(check.Width / 4, check.Height / 4);
        Assert.True(inside.A > 200);
        Assert.True(inside.R > 200 && inside.G < 60);
    }

    [Fact]
    public void OpaquePhotoIsStillEncodedAsJpeg()
    {
        using var source = new Bitmap(1400, 1400, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(source))
        {
            graphics.Clear(Color.CornflowerBlue);
        }

        byte[] original;
        using (var raw = new MemoryStream())
        {
            source.Save(raw, ImageFormat.Jpeg);
            original = raw.ToArray();
        }

        var prepared = ImageOptimizer.Prepare(original, "image/jpeg", "cover.jpg");

        Assert.True(prepared.Changed);
        Assert.Equal("image/jpeg", prepared.ContentType);
        Assert.EndsWith(".jpg", prepared.FileName);
    }
}
