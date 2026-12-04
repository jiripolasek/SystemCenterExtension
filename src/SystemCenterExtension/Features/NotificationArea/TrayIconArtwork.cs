// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class TrayIconArtwork
{
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789ABCDEFabcdef");
    private static readonly Lazy<string> Cache = new(GetCachePath);
    private static long _lastSweep;
    private static int _newFiles;

    internal static string? ImageUri(byte[]? png)
    {
        if (!IsPng(png))
        {
            return null;
        }

        try
        {
            var path = Publish(Cache.Value, png, out _);
            return new Uri(path).AbsoluteUri;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            return null;
        }
    }

    private static bool IsPng([NotNullWhen(true)] byte[]? png)
    {
        return png is { Length: > 8 } && png.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]);
    }

    internal static string Publish(string directory, byte[] png, out bool repaired)
    {
        var path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(png)) + ".png");
        repaired = !File.Exists(path);
        if (!repaired)
        {
            return path;
        }

        Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, png);
            try
            {
                File.Move(temporary, path);
                Interlocked.Increment(ref _newFiles);
            }
            catch (IOException) when (File.Exists(path))
            {
            }
        }
        finally
        {
            File.Delete(temporary);
        }

        return path;
    }

    private static string GetCachePath()
    {
        string root;
        try
        {
            root = ApplicationData.Current.LocalCacheFolder.Path;
        }
        catch (InvalidOperationException)
        {
            root = Path.GetTempPath();
        }
        catch (COMException)
        {
            root = Path.GetTempPath();
        }

        return Path.Combine(root, "SystemCenterExtension", "TrayIcons");
    }

    internal static bool MaintainCache(IEnumerable<TrayIconEntry> active)
    {
        var now = Environment.TickCount64;
        var last = Volatile.Read(ref _lastSweep);
        if (last != 0 && now - last < 300_000 && Volatile.Read(ref _newFiles) < 128 && Directory.Exists(Cache.Value))
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _lastSweep, now, last) != last)
        {
            return false;
        }

        Interlocked.Exchange(ref _newFiles, 0);
        try
        {
            var directory = new DirectoryInfo(Cache.Value);
            var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var repaired = false;
            foreach (var entry in active)
            {
                if (!IsPng(entry.Image))
                {
                    continue;
                }

                var path = Publish(directory.FullName, entry.Image, out var missing);
                live.Add(Path.GetFileName(path));
                repaired |= missing;
            }

            if (Directory.Exists(directory.FullName))
            {
                Sweep(directory, live, DateTime.UtcNow);
            }

            return repaired;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static void Sweep(DirectoryInfo directory, HashSet<string> live, DateTime now)
    {
        var kept = live.Count;
        var cutoff = now.AddDays(-7);
        foreach (var file in directory.EnumerateFiles("*.png").OrderByDescending(file => file.LastWriteTimeUtc))
        {
            if (file.Name.Length != 68 || file.Name.AsSpan(0, 64).ContainsAnyExcept(HexDigits) || live.Contains(file.Name))
            {
                continue;
            }

            if (kept < 256 && file.LastWriteTimeUtc >= cutoff)
            {
                kept++;
                continue;
            }

            try
            {
                file.Delete();
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    internal static byte[]? Capture(TrayButton button)
    {
        var previousDpi = TrayIconActions.SetThreadDpiAwarenessContext(-4);
        nint screen = 0, memory = 0, bitmap = 0, previous = 0;
        try
        {
            // Read only the icon-sized center of an unobscured Explorer button.
            var size = Math.Min(button.IconSize, 64);
            if (size < 8)
            {
                return null;
            }

            var x = button.Center.X - size / 2;
            var y = button.Center.Y - size / 2;
            var root = GetAncestor(button.Window, 2);
            if (root == 0)
            {
                return null;
            }

            foreach (var point in new[]
                     {
                         button.Center, new Point(x, y), new Point(x + size - 1, y), new Point(x, y + size - 1),
                         new Point(x + size - 1, y + size - 1)
                     })
            {
                if (GetAncestor(WindowFromPoint(new NativePoint(point.X, point.Y)), 2) != root)
                {
                    return null;
                }
            }

            screen = GetDC(0);
            if (screen == 0)
            {
                return null;
            }

            memory = CreateCompatibleDC(screen);
            if (memory == 0)
            {
                return null;
            }

            var info = new BitmapInfo
            {
                Size = 40,
                Width = size,
                Height = -size,
                Planes = 1,
                BitCount = 32
            };
            bitmap = CreateDIBSection(screen, in info, 0, out var bits, 0, 0);
            if (bitmap == 0 || bits == 0)
            {
                return null;
            }

            previous = SelectObject(memory, bitmap);
            if (previous == 0 || previous == -1 || !BitBlt(memory, 0, 0, size, size, screen, x, y, 0x00CC0020))
            {
                return null;
            }

            if (GdiFlush() == 0)
            {
                return null;
            }

            var pixels = new byte[size * size * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            using var stream = new InMemoryRandomAccessStream();
            var encoder = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask().GetAwaiter().GetResult();
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)size, (uint)size, 96, 96, pixels);
            encoder.FlushAsync().AsTask().GetAwaiter().GetResult();
            stream.Seek(0);
            using var input = stream.AsStreamForRead();
            var png = new byte[checked((int)stream.Size)];
            input.ReadExactly(png);
            return png;
        }
        catch (Exception ex) when (ex is COMException or IOException)
        {
            return null;
        }
        finally
        {
            if (previous != 0 && previous != -1)
            {
                SelectObject(memory, previous);
            }

            if (bitmap != 0)
            {
                _ = DeleteObject(bitmap);
            }

            if (memory != 0)
            {
                _ = DeleteDC(memory);
            }

            if (screen != 0)
            {
                _ = ReleaseDC(0, screen);
            }

            if (previousDpi != 0)
            {
                TrayIconActions.SetThreadDpiAwarenessContext(previousDpi);
            }
        }
    }

    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(NativePoint point);

    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(
        nint dc,
        in BitmapInfo info,
        uint usage,
        out nint bits,
        nint section,
        uint offset);

    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint obj);

    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint dest, int x, int y, int width, int height, nint source, int srcX, int srcY, uint operation);

    [LibraryImport("gdi32.dll")] private static partial int GdiFlush();

    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint obj);

    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint dc);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitCount;
        internal uint Compression, ImageSize;
        internal int PixelsPerMeterX, PixelsPerMeterY;
        internal uint ColorsUsed, ImportantColors, Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);
}
