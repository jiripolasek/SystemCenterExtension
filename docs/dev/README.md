# System Center development

[System Center README](../../README.md)

## Prerequisites

- .NET 11 SDK.
- Visual Studio with the Windows SDK 10.0.26100 and Windows Application Packaging Project (DesktopBridge) tools.
- PowerShell 7.5 or newer for repository scripts.
- PowerToys with Command Palette enabled for testing the installed extension.

## Local deployment

In Visual Studio, open `JPSoftworks.SystemCenter.slnx`, select **x64** or **ARM64**, and deploy the **JPSoftworks.SystemCenter.Package** project from the **Publishing** solution folder. Reload extensions in Command Palette, then search for **System Center**.

To deploy and reload Command Palette from PowerShell, run this from the repository root.

```powershell
./eng/Test-Package.ps1 -Platform x64 -Aot
```

The script registers the package for the current user, preserves app data, and reloads Command Palette. Omit `-Aot` for a managed development package or select `-Platform ARM64` on Windows on Arm. For deployment to a VM, see the [Hyper-V deployment guide](HyperVDeployment.md).

## Build and test

Run these commands from the repository root.

```powershell
./Test.ps1 -Configuration Debug
./Build.ps1 -Platform x64 -Aot
```

`Test.ps1` builds the managed application and runs smoke checks using the PowerShell 7.7 .NET tool. To run optional device and sign-in checks directly, use PowerShell 7.7 or newer and pass the managed `JPSoftworks.SystemCenter.dll` to `tests/Smoke.ps1 -AssemblyPath` with `-RequireAudio` or `-TestSignInHint`.

`Build.ps1` produces an unsigned MSIX under `artifacts/`. Use `-Platform ARM64` to cross-build for Windows on Arm.

Run `./eng/Format.ps1` to format C# and XAML, or `./eng/Format-Modified.ps1` to format only changed and new files.

### Manual VPN reconnect test

Run `.\eng\Test-LocalVpn.ps1 Start` to connect two Windows VPN profiles to separate local servers. This uses a Debian WSL 2 distribution named `Debian` in NAT networking mode and downloads SoftEther packages from Debian. The profiles use split tunneling. Open Command Palette and search for **Reconnect VPN** while running these commands from the repository root.

| Command | Expected search result |
| --- | --- |
| `.\eng\Test-LocalVpn.ps1 Drop A` | **Reconnect VPN** shows System Center Test VPN A and can reconnect it directly. Leave it down for the next step. |
| `.\eng\Test-LocalVpn.ps1 Drop B` | **Reconnect VPN** shows **Choose from 2 disconnected VPNs**. Open the picker to see A and B, or leave the search result on screen for the next step. |
| Choose A in the picker, or run `.\eng\Test-LocalVpn.ps1 Connect A` | The search result's subtitle changes to **System Center Test VPN B** and its action reconnects B directly. An open picker lists only B. |
| Select **Reconnect VPN**, or run `.\eng\Test-LocalVpn.ps1 Connect B` | The command disappears once both VPNs are connected. |

Each drop ends the connection at its server and waits for IPsec to release it. If Windows asks for sign-in, use `cmdpal` and the password from `.\eng\Test-LocalVpn.ps1 Password`. Use `Status` to check the connections, `Start` to reconnect both, and `Stop` to remove both profiles, servers, and test credentials.

## Project layout

- `src/SystemCenterExtension/Features/` contains feature pages and their Windows implementations.
- `src/SystemCenterExtension/Shared/` contains the Command Palette provider and shared UI.
- `src/SystemCenterExtension.Package/` contains the package manifest and artwork. The package launches `JPSoftworks.SystemCenter\JPSoftworks.SystemCenter.exe`.

## Releases

In GitHub Actions, run **Tag release** on the branch to release. It reads the package version from the manifest, checks for matching notes in `CHANGELOG.md`, and starts **Release** with the version tag. For an existing tag, run **Release** and enter the tag in the **Existing version tag** field.

Release builds x64 and ARM64 Store upload packages, saves them as workflow artifacts, and prepares a GitHub release draft. WinGet submission uses the repository variable `WINGET_PACKAGE_IDENTIFIER` and secret `WINGET_TOKEN`. Configure them when a WinGet listing is ready.
