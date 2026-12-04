// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Networking.ActiveDirectory;
using Windows.Win32.NetworkManagement.NetManagement;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record LocalUser(string Name, string? FullName, uint Rid);

internal static class LocalUserAccounts
{
    internal static LocalUser[]? Read(DSROLE_MACHINE_ROLE? role)
    {
        if (role is DSROLE_MACHINE_ROLE.DsRole_RolePrimaryDomainController or DSROLE_MACHINE_ROLE.DsRole_RoleBackupDomainController)
        {
            return [];
        }

        if (role is not (DSROLE_MACHINE_ROLE.DsRole_RoleStandaloneWorkstation or DSROLE_MACHINE_ROLE.DsRole_RoleMemberWorkstation
            or DSROLE_MACHINE_ROLE.DsRole_RoleStandaloneServer or DSROLE_MACHINE_ROLE.DsRole_RoleMemberServer))
        {
            return null;
        }

        try
        {
            using var visibility
                = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\SpecialAccounts\UserList");
            return ReadAccounts(visibility);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static unsafe LocalUser[]? ReadAccounts(RegistryKey? visibility)
    {
        var users = new SortedDictionary<string, LocalUser>(StringComparer.OrdinalIgnoreCase);
        uint resume = 0;
        const uint moreData = 234;
        while (true)
        {
            var previous = resume;
            byte* buffer = null;
            uint count = 0;
            uint total = 0;
            try
            {
                var status = PInvoke.NetUserEnum(
                    default, 20, NET_USER_ENUM_FILTER_FLAGS.FILTER_NORMAL_ACCOUNT, &buffer, 64 * 1024, &count, &total, &resume);
                if (status is not (0 or moreData))
                {
                    return null;
                }

                var accounts = (USER_INFO_20*)buffer;
                for (uint index = 0; index < count; index++)
                {
                    var account = accounts[index];
                    if (account.usri20_name.Value == null)
                    {
                        continue;
                    }

                    var name = account.usri20_name.ToString();
                    var signInValue = visibility?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as int?;
                    if (!Include(name, account.usri20_user_id, account.usri20_flags, signInValue))
                    {
                        continue;
                    }

                    var fullName = account.usri20_full_name.Value == null ? null : account.usri20_full_name.ToString().Trim();
                    users[name] = new(
                        name,
                        string.IsNullOrEmpty(fullName) || string.Equals(fullName, name, StringComparison.OrdinalIgnoreCase)
                            ? null
                            : fullName, account.usri20_user_id);
                }

                if (status == 0)
                {
                    return [.. users.Values];
                }

                if (previous == resume)
                {
                    return null;
                }
            }
            finally
            {
                if (buffer != null)
                {
                    _ = PInvoke.NetApiBufferFree(buffer);
                }
            }
        }
    }

    internal static bool Include(string name, uint rid, USER_ACCOUNT_FLAGS flags, int? signInValue)
    {
        return signInValue != 0
               && !string.IsNullOrWhiteSpace(name)
               && !flags.HasFlag(USER_ACCOUNT_FLAGS.UF_ACCOUNTDISABLE)
               && rid is not (503 or 504)
               && !(rid == 1001 && name.Equals("WSIAccount", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool CanSelectSignedOutUser(DSROLE_MACHINE_ROLE? role)
    {
        return role switch
        {
            DSROLE_MACHINE_ROLE.DsRole_RoleStandaloneWorkstation or DSROLE_MACHINE_ROLE.DsRole_RoleStandaloneServer => true,
            DSROLE_MACHINE_ROLE.DsRole_RoleMemberWorkstation or DSROLE_MACHINE_ROLE.DsRole_RoleMemberServer => Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\System", "EnumerateLocalUsers", null) is 1,
            _ => false,
        };
    }

    internal static unsafe DSROLE_MACHINE_ROLE? ReadMachineRole()
    {
        byte* buffer = null;
        try
        {
            // The account database on a domain controller contains domain users.
            if (PInvoke.DsRoleGetPrimaryDomainInformation(default, DSROLE_PRIMARY_DOMAIN_INFO_LEVEL.DsRolePrimaryDomainInfoBasic, &buffer)
                != 0
                || buffer == null)
            {
                return null;
            }

            return ((DSROLE_PRIMARY_DOMAIN_INFO_BASIC*)buffer)->MachineRole;
        }
        finally
        {
            if (buffer != null)
            {
                PInvoke.DsRoleFreeMemory(buffer);
            }
        }
    }
}
