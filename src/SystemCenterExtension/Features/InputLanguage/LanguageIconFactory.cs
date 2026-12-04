// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal static class LanguageIconFactory
{
    private static readonly ConcurrentDictionary<string, IconInfo> DockIcons = new(StringComparer.Ordinal);

    public static IconInfo GetIcon(string? indicator, bool selected = false)
    {
        var letters = GetLetters(indicator);
        return letters.Length == 0 ? Icons.Keyboard : new IconInfo($"|Initials|{letters}|{(selected ? "info" : "neutral")}|square");
    }

    internal static IconInfo GetDockIcon(string? indicator)
    {
        var letters = GetLetters(indicator);
        return letters.Length == 0 ? Icons.Keyboard : DockIcons.GetOrAdd(letters, CreateDockIcon);
    }

    private static string GetLetters(string? indicator)
    {
        return new string((indicator ?? string.Empty).Where(char.IsLetterOrDigit).Take(3).ToArray()).ToUpperInvariant();
    }

    private static IconInfo CreateDockIcon(string letters)
    {
        IconInfo TransparentInitials()
        {
            return new($"|Initials|{letters}|transparent|square");
        }

        try
        {
            using var font = new FontFamily("Segoe UI Semibold");
            using var format = StringFormat.GenericTypographic;
            using var glyphs = new GraphicsPath();
            glyphs.AddString(letters, font, (int)FontStyle.Regular, 100, PointF.Empty, format);
            var bounds = glyphs.GetBounds();
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return TransparentInitials();
            }

            const float size = 32;
            const float maxLetterWidth = 29;
            const float maxLetterHeight = 20;
            var scale = Math.Min(maxLetterWidth / bounds.Width, maxLetterHeight / bounds.Height);
            var x = (size - bounds.Width * scale) / 2 - bounds.X * scale;
            var y = (size - bounds.Height * scale) / 2 - bounds.Y * scale;
            using var fit = new Matrix(scale, 0, 0, scale, x, y);
            glyphs.Flatten(fit, 0.05f);

            var points = glyphs.PathPoints;
            var types = glyphs.PathTypes;
            var outline = new StringBuilder();
            for (var i = 0; i < points.Length; i++)
            {
                var type = (PathPointType)types[i];
                outline.Append((type & PathPointType.PathTypeMask) == PathPointType.Start ? 'M' : 'L');
                outline.Append(CultureInfo.InvariantCulture, $"{points[i].X:0.##},{points[i].Y:0.##}");
                if ((type & PathPointType.CloseSubpath) != 0)
                {
                    outline.Append('Z');
                }
            }

            IconData CreateThemedSvg(double foregroundOpacity)
            {
                var foreground = foregroundOpacity.ToString("0.######", CultureInfo.InvariantCulture);
                var rule = (foregroundOpacity * 0.55).ToString("0.######", CultureInfo.InvariantCulture);
                return new(
                    "|ThemedSvg|<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32' fill='{{ThemeColor}}'"
                    + $" fill-opacity='{foreground}'>"
                    + $"<title>{letters}</title>"
                    + "<path d='M1 2.5H31M1 29.5H31' fill='none' stroke='{{ThemeColor}}'"
                    + $" stroke-opacity='{rule}' stroke-width='1.5' stroke-linecap='round'/>"
                    + $"<path fill-rule='evenodd' d='{outline}'/></svg>");
            }

            // Match the TextFillColorSecondary brush used by Command Palette.
            return new IconInfo(CreateThemedSvg(158 / 255d), CreateThemedSvg(197 / 255d));
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException)
        {
            return TransparentInitials();
        }
    }
}
