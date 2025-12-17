using Serilog;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace PngToIcon;

internal static class Convert
{
    internal static void Execute(FileInfo input, string? from, string? to)
    {
        string? outputDir = Path.GetDirectoryName(input.FullName);
        ArgumentNullException.ThrowIfNull(outputDir);

        string inputNameWithoutExt = Path.GetFileNameWithoutExtension(input.FullName);
        string outputIcon = $"{inputNameWithoutExt}.ico";
        outputIcon = Path.Combine(outputDir, outputIcon);
        Log.Information("Converting {Input} to {Output}", input.FullName, outputIcon);

        int[] sizes = [256, 128, 64, 48, 32, 24, 16];

        using MemoryStream ms = new();
        using (BinaryWriter writer = new(ms))
        {
            // Icon header
            writer.Write((short)0); // reserved
            writer.Write((short)1); // image type: icon
            writer.Write((short)sizes.Length); // number of images

            var imageDatas = sizes.Select(size =>
            {
                using var srcImage = Image.Load<Rgba32>(input.FullName);

                // Resize to desired size
                using var image = srcImage.Clone(ctx => ctx.Resize(new ResizeOptions
                {
                    Size = new Size(size, size),
                    Mode = ResizeMode.Max
                }));

                if (from is not null && to is not null)                    
                    ConvertShade(image, from, to);

                using MemoryStream imgMs = new();
                // Save as PNG inside ICO for modern Windows
                image.Save(imgMs, new PngEncoder());
                var data = imgMs.ToArray();
                return (size, data);
            }).ToList();

            var offset = 6 + 16 * sizes.Length;
            foreach (var (size, data) in imageDatas)
            {
                writer.Write((byte)size); // width
                writer.Write((byte)size); // height
                writer.Write((byte)0); // colors
                writer.Write((byte)0); // reserved
                writer.Write((short)1); // color planes
                writer.Write((short)32); // bits per pixel
                writer.Write(data.Length); // size of data
                writer.Write(offset); // offset
                offset += data.Length;
            }

            foreach (var (_, data) in imageDatas)
            {
                writer.Write(data);
            }
        }

        File.WriteAllBytes(outputIcon, ms.ToArray());
        Log.Information("Conversion complete");
    }

    static void ConvertShade(Image<Rgba32> image, string from, string to)
    {
        var (fromStart, fromMid, fromEnd) = ColorToHSL(from);
        var (toHtart, toMid, toEnd) = ColorToHSL(to);

        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    ref var p = ref row[x];
                    // skip fully transparent
                    if (p.A == 0) continue;

                    // convert to 0..1 range
                    double r = p.R / 255.0;
                    double g = p.G / 255.0;
                    double b = p.B / 255.0;

                    // RGB -> HSL
                    RgbToHsl(r, g, b, out double h, out double s, out double l);

                    // If hue is in from range shift range
                    if (h >= fromStart && h <= fromEnd)
                    {
                        h = toMid; 
                        HslToRgb(h, s, l, out double nr, out double ng, out double nb);
                        p.R = (byte)ClampToByte(nr * 255.0);
                        p.G = (byte)ClampToByte(ng * 255.0);
                        p.B = (byte)ClampToByte(nb * 255.0);
                    }
                }
            }
        });
    }

    static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
    {
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-10)
        {
            // achromatic
            h = 0.0;
            s = 0.0;
        }
        else
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);

            h = Math.Abs(max - r) < 1e-10
                ? (g - b) / d + (g < b ? 6.0 : 0.0)
                : Math.Abs(max - g) < 1e-10 ? (b - r) / d + 2.0 : (r - g) / d + 4.0;

            h *= 60.0; // convert to degrees
        }
    }

    static void HslToRgb(double hDeg, double s, double l, out double r, out double g, out double b)
    {
        double h = hDeg / 360.0;
        if (s == 0.0)
        {
            r = g = b = l; // achromatic
        }
        else
        {
            double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            double p = 2.0 * l - q;
            r = HueToRgb(p, q, h + 1.0 / 3.0);
            g = HueToRgb(p, q, h);
            b = HueToRgb(p, q, h - 1.0 / 3.0);
        }
    }

    static double HueToRgb(double p, double q, double t)
    {
        if (t < 0) t += 1.0;
        if (t > 1) t -= 1.0;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 1.0 / 2.0) return q;
        return t < 2.0 / 3.0 ? p + (q - p) * (2.0 / 3.0 - t) * 6.0 : p;
    }

    static double ClampToByte(double v) => v < 0 ? 0 : v > 255 ? 255 : v;

    static (double, double, double) ColorToHSL(string color)
    {
        /*
        Main HSL color ranges (approximate hues in degrees):

        - Red:       345° - 15°  (wraps around 360 -> 0)
        - Orange:     15° - 45°
        - Yellow:     45° - 75°
        - Green:      75° - 165°  (includes lime -> pure green)
        - Cyan:      165° - 195°
        - Blue:      195° - 255°
        - Purple:    255° - 285°
        - Magenta:   285° - 330°
        - Pink/Rose: 330° - 345°

        Notes on saturation/lightness for non-hue colors:
        - Black:    very low lightness (L <= ~0.05)
        - White:    very high lightness (L >= ~0.95)
        - Gray/Silver: low saturation (S <= ~0.10) with intermediate lightness

        These ranges are approximate and can be tuned. When classifying a pixel by "main color":
        1) If L <= 0.05 treat as Black.
        2) Else if L >= 0.95 treat as White.
        3) Else if S <= 0.10 treat as Gray/Silver (depending on L).
        4) Otherwise use the H (hue) degree to pick the color bucket above.

        Use these ranges when mapping or shifting hues (for example replacing "blue" hues with "orange").
        */
        return color.ToLower() switch
        {
            "blue" => (195.0, 225.0, 255.0),
            "cyan" => (165.0, 180.0, 195.0),
            "green" => (75.0, 120.0, 165.0),
            "magenta" => (285.0, 307.0, 330.0),
            "orange" => (15, 30.0, 45.0),
            "pink" => (330.0, 337.0, 345.0),
            "purple" => (255.0, 260.0, 285.0),
            "yellow" => (45.0, 60.0, 75.0),
            _ => throw new ArgumentException($"Unsupported color: {color}"),
        };
    }
}
