// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Text.Json;

namespace JPSoftworks.SystemCenterExtension;

[Flags]
internal enum ProviderGroup
{
    None = 0,
    Volume = 1 << 0,
    Accessibility = 1 << 1,
    TrayNotifications = 1 << 2,
    Audio = 1 << 3,
    Connectivity = 1 << 4,
    Display = 1 << 5,
    Power = 1 << 6,
    SystemTools = 1 << 7,
    All = Volume | Accessibility | TrayNotifications | Audio | Connectivity | Display | Power | SystemTools,
}

internal sealed class CmdPalProviderVisibility(string? providerKeyPrefix, Func<string?> settingsPath)
{
    private static readonly ProviderGroup[] Groups =
    [
        ProviderGroup.Volume, ProviderGroup.Accessibility, ProviderGroup.TrayNotifications, ProviderGroup.Audio,
        ProviderGroup.Connectivity, ProviderGroup.Display, ProviderGroup.Power, ProviderGroup.SystemTools,
    ];

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Profile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private bool _refreshPending;

    internal ProviderGroup EnabledGroups()
    {
        if (providerKeyPrefix is null || settingsPath() is not { } path)
        {
            return ProviderGroup.All;
        }

        lock (this._gate)
        {
            if (!this._profiles.TryGetValue(path, out var profile))
            {
                profile = new Profile(path);
                this._profiles.Add(path, profile);
            }

            this.Update(profile);
            return profile.Enabled;
        }
    }

    internal bool Refresh()
    {
        lock (this._gate)
        {
            foreach (var profile in this._profiles.Values)
            {
                this.Update(profile);
            }

            var changed = this._refreshPending;
            this._refreshPending = false;
            return changed;
        }
    }

    private void Update(Profile profile)
    {
        try
        {
            var file = new FileInfo(profile.Path);
            if (!file.Exists)
            {
                return;
            }

            var stamp = (file.LastWriteTimeUtc, file.Length);
            if (stamp == profile.Stamp)
            {
                return;
            }

            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var json = JsonDocument.Parse(stream);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var enabled = ProviderGroup.All;
            if (json.RootElement.TryGetProperty("ProviderSettings", out var providers))
            {
                if (providers.ValueKind != JsonValueKind.Object)
                {
                    return;
                }

                foreach (var group in Groups)
                {
                    // The group name matches the AppExtension Id in the manifest.
                    if (providers.TryGetProperty(providerKeyPrefix + group, out var settings)
                        && settings.ValueKind == JsonValueKind.Object
                        && settings.TryGetProperty("IsEnabled", out var value)
                        && value.ValueKind == JsonValueKind.False)
                    {
                        enabled &= ~group;
                    }
                }
            }

            profile.Stamp = stamp;
            this._refreshPending |= profile.Enabled != enabled;
            profile.Enabled = enabled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // CmdPal may be rewriting the file. Keep the last complete snapshot.
        }
    }

    private sealed class Profile(string path)
    {
        internal string Path { get; } = path;

        internal (DateTime, long)? Stamp { get; set; }

        internal ProviderGroup Enabled { get; set; } = ProviderGroup.All;
    }
}
