// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record TrayPlacement(string Title, bool InOverflow);

internal sealed class TrayLayout
{
    internal bool DefaultOverflow { get; init; } = true;

    internal Dictionary<string, TrayPlacement> Choices { get; } = new(StringComparer.Ordinal);

    internal bool SameAs(TrayLayout other)
    {
        return this.DefaultOverflow == other.DefaultOverflow
               && this.Choices.Count == other.Choices.Count
               && this.Choices.All(pair => other.Choices.TryGetValue(pair.Key, out var value) && pair.Value == value);
    }
}

internal sealed class TrayLayoutStore(string path)
{
    internal const string UserPath = @"Software\SystemCenterExtension\TrayLayout";
    private const string DefaultValue = "DefaultOverflow";
    private const string BulkDefaultValue = "BulkDefault";

    internal TrayLayout Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        var (inOverflow, generation) = ReadDefault(key);
        var layout = new TrayLayout { DefaultOverflow = inOverflow };
        if (key is null)
        {
            return layout;
        }

        foreach (var name in key.GetValueNames())
        {
            if (TrayPlacementId.IsPersistent(name)
                && key.GetValue(name) is string[] { Length: 2 or 3 } parts
                && (generation is null ? parts.Length == 2 : parts.Length == 3 && parts[2] == generation)
                && parts[0] is "dock" or "overflow")
            {
                layout.Choices[name] = new TrayPlacement(parts[1], parts[0] == "overflow");
            }
        }

        return layout;
    }

    internal void Set(string id, string title, bool? inOverflow)
    {
        if (!TrayPlacementId.IsPersistent(id))
        {
            throw new ArgumentException("Expected a persistent tray identifier.", nameof(id));
        }

        using var key = Registry.CurrentUser.CreateSubKey(path);
        if (inOverflow is bool hidden)
        {
            var (_, generation) = ReadDefault(key);
            var placement = hidden ? "overflow" : "dock";
            string[] parts = generation is null ? [placement, title] : [placement, title, generation];
            key.SetValue(id, parts, RegistryValueKind.MultiString);
        }
        else
        {
            key.DeleteValue(id, throwOnMissingValue: false);
        }
    }

    internal void SetDefault(bool inOverflow, bool resetChoices)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        var generation = resetChoices ? Guid.NewGuid().ToString("N") : ReadDefault(key).Generation;
        if (generation is null)
        {
            key.SetValue(DefaultValue, inOverflow ? 1 : 0, RegistryValueKind.DWord);
        }
        else
        {
            // Publish the new default and invalidate old choices in one write.
            key.SetValue(BulkDefaultValue, new[] { inOverflow ? "overflow" : "dock", generation }, RegistryValueKind.MultiString);
        }
    }

    private static (bool InOverflow, string? Generation) ReadDefault(RegistryKey? key)
    {
        if (key?.GetValue(BulkDefaultValue) is string[] { Length: 2 } parts && parts[0] is "dock" or "overflow")
        {
            return (parts[0] == "overflow", parts[1]);
        }

        return (key?.GetValue(DefaultValue) is not 0, null);
    }
}

internal static class TrayPlacementId
{
    private static readonly SearchValues<char> UpperHexDigits = SearchValues.Create("0123456789ABCDEF");

    internal static string Registered(Guid guid, string executable, uint uid)
    {
        if (guid != Guid.Empty)
        {
            return "guid." + guid.ToString("N");
        }

        var path = executable.Replace('/', '\\');
        // A packaged app's install directory includes its version and architecture.
        const string marker = @"\WindowsApps\";
        var start = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            start += marker.Length;
            var end = path.IndexOf('\\', start);
            if (end > start)
            {
                var parts = path[start..end].Split('_');
                if (parts.Length == 5 && Version.TryParse(parts[1], out _) && parts[0].Length > 0 && parts[4].Length > 0)
                {
                    path = "package:" + parts[0] + "_" + parts[4] + path[end..];
                }
            }
        }

        return "app." + Hash(path.ToUpperInvariant() + "\n" + uid.ToString(CultureInfo.InvariantCulture));
    }

    internal static string ByName(string title)
    {
        return "name." + Hash(title.Trim().ToUpperInvariant());
    }

    internal static bool IsRegistered(string id)
    {
        return (id.StartsWith("guid.", StringComparison.Ordinal) && id.Length == 37 && Guid.TryParseExact(id.AsSpan(5), "N", out _))
               || (id.StartsWith("app.", StringComparison.Ordinal) && id.Length == 68 && IsHash(id.AsSpan(4)));
    }

    internal static bool IsPersistent(string id)
    {
        return IsRegistered(id) || (id.StartsWith("name.", StringComparison.Ordinal) && id.Length == 69 && IsHash(id.AsSpan(5)));
    }

    private static bool IsHash(ReadOnlySpan<char> hash)
    {
        return !hash.ContainsAnyExcept(UpperHexDigits);
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
