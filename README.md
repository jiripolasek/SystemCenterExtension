<div align="center">

<p>
  <img src="./art/StoreLogo.png" alt="System Center logo with four colorful diamonds" width="200" height="200">
</p>

<h1>System Center<br />for Command Palette</h1>

</div>

Control Windows audio, networking, displays, and more from PowerToys Command Palette. Search for an action on Home, browse device status in **System Center**, or pin frequently used controls to the dock.

See the [changelog](CHANGELOG.md) for release notes.

<div align="center">
  <img src="./art/command-palette-and-dock.png" alt="System Center display and projection commands in Command Palette Home beneath the Dock">
</div>

## Features

- **Audio and microphones** with exact volume, per-app mixing and device routing, and live microphone activity.
- **Network and Bluetooth** with Wi-Fi profiles, local IP addresses, VPN connections, and Bluetooth battery levels.
- **Display and desktop** with projection, HDR, brightness, refresh rate, and desktop controls.
- **Battery and power** with battery health, saver status, and power modes for AC and battery.
- **Windows shortcuts** for accessibility, privacy, input languages, switching users, and ejecting USB drives.
- **Dock bands** for quick access to audio, networking, system actions, notifications, and tray icons.

## Installation

> [!NOTE]
> Install PowerToys and enable Command Palette. [Get Microsoft PowerToys](https://apps.microsoft.com/detail/xp89dcgq3k6vld).

System Center targets Windows 10 build 19041 and later on x64 and ARM64. Available controls depend on your version of Windows and hardware.

### Run from source

Build and deploy the extension with Visual Studio or PowerShell, then search for **System Center** in Command Palette. See the [build prerequisites](docs/dev/README.md#prerequisites) and [local deployment steps](docs/dev/README.md#local-deployment).

## Usage

In Command Palette settings, **Installed** lists these entries from the System Center MSIX. Each entry has its own enable switch. **System Center** opens Home and Quick controls. Those pages show controls for the groups enabled in that Command Palette installation.

| Provider | Commands and controls |
| --- | --- |
| **System Center - Volume** | Standalone volume and mute shortcuts |
| **System Center - Audio devices & mixer** | Audio devices, per-app mixer, microphone, and camera and microphone access |
| **System Center - Connectivity** | Wi-Fi, Bluetooth, VPN, hotspot, airplane mode, and IP addresses |
| **System Center - Display & desktop** | Casting, projection, brightness, HDR, and desktop actions |
| **System Center - Power & battery** | Battery health, energy saver, and power modes |
| **System Center - System tools & session** | System menu, maintenance, input language, touch keyboard, and USB drives |
| **System Center - Accessibility** | Accessibility controls and live captions |
| **System Center - Tray & notifications** | Notification center and tray icons |

Search from Command Palette Home to run a command directly, or open **System Center** to browse the full set of controls. Home subtitles show live status where available, including output volume, the local IP address, and the active keyboard layout.

### Home commands

| To | Search for |
|---|---|
| Adjust volume | **Toggle speaker mute**, **Volume up**, **Volume down**, **Set volume...** |
| Manage audio devices and apps | **Switch audio output...**, **Switch microphone...**, **Open volume mixer**, **Toggle app mute**, **Set current app volume...** |
| Manage the microphone | **Toggle microphone mute**, **Which apps are using my microphone?**, **Test microphone** |
| Manage Wi-Fi and Bluetooth | **Toggle Wi-Fi**, **Browse Wi-Fi networks...**, **Share current Wi-Fi...**, **Copy local IP address**, **Toggle Bluetooth** on supported radios, **Browse Bluetooth devices...** |
| Manage VPN and other connections | **Copy public IP address**, **Connect VPN...**, **Reconnect VPN**, **Disconnect VPN...**, **Toggle airplane mode**, **Toggle mobile hotspot** |
| Change display settings | **Open Cast**, **Open Project**, **Set projection mode**, **Toggle HDR**, **Set display brightness...**, **Set display refresh rate...**, **Toggle presentation mode**, **Turn off displays**, **Toggle night light** |
| Manage the desktop | **Show desktop**, **Open Task View**, **Toggle desktop icons** |
| Check battery and power | **Show battery health**, **Energy saver** or **Battery saver**, **Set power mode** |
| Eject a USB disk | **Eject USB drive**, the volume label, or the drive letter |
| Manage accessibility and privacy | **Toggle live captions**, **Toggle camera access**, **Toggle camera access for this user**, **Toggle microphone access for this user** |
| Change the keyboard layout | **Next input language**, **Switch input language...**, **Open touch keyboard** |
| Open notifications or choose which tray icons appear in the Dock | **Open notification center**, **Manage tray icons for the Dock...** |
| Troubleshoot Windows | **Flush DNS cache**, **Clean temporary files**, **Rebuild icon and thumbnail caches**, **Reduce memory usage**, **Reset graphics driver** |

#### Maintenance

Find **Restart Windows Explorer** under **System > Maintenance** alongside the other maintenance commands. **Clean temporary files** deletes unlocked files in your local Temp folder that were last modified more than seven days ago. **Reduce memory usage** trims the working sets of accessible, non-elevated processes in your Windows session. **Reset graphics driver** sends the Windows graphics recovery shortcut (Win+Ctrl+Shift+B).

#### Audio and microphone

**System Center - Volume** appears separately under **Installed** in Command Palette settings. Disable that entry if you prefer volume shortcuts from another extension. The mixer, device pickers, and microphone controls are available through **System Center - Audio devices & mixer**.

**Volume up** and **Volume down** change the default output in 5% steps. **Set volume...** takes an exact percentage. The mute commands show the current default device and its mute state.

**Toggle app mute** and **Set current app volume...** target the app active just before you opened Command Palette. The subtitle names the app. Muting preserves the volume of each session across all active outputs, and setting volume preserves mute.

**Which apps are using my microphone?** lists active sessions on the default input, including unidentified apps. **Test microphone** opens Windows Sound settings for that input. Select **Start test** under **Test your microphone**.

**Open volume mixer** groups apps by playback device, with **System sounds** first. Press Enter on an app to toggle mute. Use Ctrl+Shift+V for an exact level, Ctrl with + or - on the numeric keypad for 5% steps, or Ctrl+Shift+0 through 4 for presets from 0% to 100% in 25% steps. An app with several sessions shows their volume range. An exact value or preset sets every session to the chosen level. The **Mixer controls** section has **Master volume** and a shortcut to the Windows mixer.

An identified app's row shows saved input and output devices that differ from the Windows defaults. Use **Set output device...** or **Set input device...** in its context menu to change that preference, or choose **System default**. An app may need to reopen its audio stream before the change takes effect.

Use **Switch audio output...** or **Switch microphone...** to choose a default for media and calls. The device context menu lets you change an individual role and toggle **Listen to this device** for a microphone. Supported devices show the current audio enhancements and listening states.

#### Network and privacy

**Toggle Wi-Fi** turns all adjustable radios off if any are on, or turns them on if all are off. Wi-Fi and Bluetooth subtitles follow changes in Quick Settings. **Toggle airplane mode** shows the current state when Windows reports it and can use the switch in Windows Settings if the direct state check is unavailable. **Toggle mobile hotspot** uses your Windows hotspot configuration.

**Share current Wi-Fi...** opens Wi-Fi settings and, when available, the connected network's properties. On supported Windows versions, select **Show** beside **Wi-Fi network password** to display the QR code.

**Copy public IP address** looks up your public IPv4 address. On first use, it asks you to allow lookups and choose either ipify or Cloudflare (icanhazip). System Center remembers the choice for your Windows user. The selected provider sees the public IP address used for each request. The copy command's context menu also offers **Refresh public IP address**, **Copy public IPv6 address**, and **Public IP lookup settings**. Use lookup settings to change providers, enable automatic refresh, or turn lookups off.

**Connect VPN...** lists disconnected Windows VPN profiles for the current user and all users. **Disconnect VPN...** lists active connections and offers **Reconnect** for a saved VPN. Both pickers refresh when Windows reports a VPN connection change. Windows handles VPN sign-in, and both pickers are also available under **Wi-Fi & network**.

Search for **Reconnect VPN** after System Center sees a saved VPN disconnect. If one VPN is down, the command shows its name and reconnects it directly. If several are down, it opens a picker so you can choose which one to reconnect. The command disappears once all of them reconnect.

**Toggle camera access** opens Camera privacy settings and switches device-wide access. The two **for this user** commands change app access for the current user and follow Windows privacy settings. They can use the matching Settings switch if the direct call is unavailable and report when Windows or an organization controls the setting.

#### Display, power, and storage

Search **Set projection mode** to choose PC screen only, Duplicate displays, Extend displays, or Second screen only. **Toggle HDR** opens a picker when several displays support HDR. **Turn off displays** powers down local monitors until input wakes them. **Toggle night light** uses the switch in Windows Settings.

**Set display brightness...** adjusts displays with Windows WMI brightness controls, typically built-in panels. Choose a display if several are adjustable. Pick 0%, 25%, 50%, 75%, or 100%, or type a whole percentage such as `42` or `42%` and press Enter. On PowerToys 0.100 or later, **Custom brightness...** also opens a percentage field. The command reports the nearest supported level after Windows confirms it.

**Set display refresh rate...** lists fixed rates for the current resolution. Confirm the new rate within 15 seconds to keep it.

**Show battery health** compares full-charge capacity with design capacity when the battery reports both. Choose **Open battery report** to generate and open the Windows report. **Energy saver** or **Battery saver** shows the current status and opens its Windows settings. Search **Set power mode** to find available modes such as **Best power efficiency**, **Balanced**, and **Best performance**. Results show **Plugged in** or **On battery** and mark the active mode **Current**.

**Eject USB drive** shows one result per ejectable USB disk, with all mounted drive letters in the title. For example, search for **Eject USB drive - Backup (E:)**. Select the result to request safe removal. The command verifies the disk and reports the reason if Windows blocks removal.

### System Center pages

| Page | What you can do |
|---|---|
| **System** | Open Windows Settings, Task Manager, This PC, your home folder, Documents, Pictures, or a drive. Sleep, hibernate, shut down, restart, lock, sign out, or switch users. |
| **Wi-Fi & network** | Copy your local IP, check adapter link speed, open Cloudflare Speed Test, or manage connections and saved profiles. Windows Settings handles networks that require enterprise setup. |
| **Bluetooth devices** | Browse paired devices in name order. Select **Find nearby devices** to scan for unpaired devices or **Hide nearby devices** to clear the results. Bluetooth Classic and Low Energy endpoints in the same Windows device container appear together. Open a device to see battery readings for each transport, including the last known levels for disconnected devices. |
| **Volume & mixer** | Adjust master volume, choose playback and recording devices, or open the per-app mixer. Select **Master volume** to toggle mute. It supports the same volume shortcuts as the mixer. |
| **Battery & power** | Check the active plan, change the power mode, and manage Energy saver or Battery saver when supported. Choose an automatic battery threshold on supported devices. The page offers plan selection when power modes are unavailable. |
| **Cast & projection** | Open Cast or Project, switch display layout, control HDR on supported displays, toggle presentation mode, or turn off monitors. |
| **Input language** | See installed keyboard layouts and select a layout for the foreground window. |
| **Accessibility** | Check accessibility status and operate supported controls. **Color filters** opens Settings when its shortcut is disabled. **Mono audio** opens its Windows setting. |
| **Manage tray icons** | Choose which notification area icons appear on the dock or in tray overflow. |

**Switch user** lists signed-in sessions and enabled local users by their short login names. It respects accounts hidden from Windows sign-in and keeps the qualifier on domain accounts. Select a disconnected session to open its lock screen, or a signed-out local account to request its sign-in tile. **Choose a user at sign-in** opens the account chooser. Windows handles authentication.

If Wi-Fi scanning needs permission, select **Request or retry Wi-Fi access**. If Windows denies access, open **Location privacy settings**, update the permission, and retry. Forgetting a network asks you to confirm the saved profile for the selected adapter.

### Dock bands

Open **Add band** and look for entries beginning with **System Center -**.

Use **Pin to Dock** on a command or page to add a shortcut. Entries such as **Browse Wi-Fi networks...**, **Toggle microphone mute**, and both IP copy commands pin their existing live bands. Pickers such as **Switch audio output...** open from a single dock button. [Command-by-command dock inventory](docs/dev/Dockability.md)

- **Quick controls** opens a searchable list of controls from enabled System Center groups. Subtitles add details where useful, and tags show live status where available. Each control keeps its context actions. **Tray icons** opens the tray list and its overflow.
- **Audio** shows the default output, volume, and mute state as they change. It supports the volume shortcuts from **Master volume**, plus Ctrl+Shift+M for mute.
- **Microphone mute** toggles the default input with one click. Hover for its name, mute state, and active apps. The band shows the listening icon while the unmuted input is in use, and keeps the mute icon when muted.
- **Wi-Fi & network** shows the current connection's local IP address and opens the network page.
- **Local IP** shows the current adapter's address and follows Windows network changes. Select it to copy the address. The dock band and the **Copy local IP address** Home command both offer **Refresh local IP address**, **Copy local IPv6 address**, and **Choose adapter...** in their context menus.
- **Public IP** shows the latest IPv4 address as its title so it fits in compact mode. Select it to copy the address. Its context menu offers **Refresh public IP address** and **Copy public IPv6 address**, which looks up IPv6 using your selected provider. A failed refresh marks the last address as stale. With **Enable automatic refresh** turned on in **Public IP lookup settings**, System Center checks on startup and every 15 minutes while running, even if the band is unpinned.
- **System menu** opens the System page. Right-click the dock button for a Win+X-style menu with Windows tools, Terminal, and **Shut down or sign out**.
- **Show desktop** toggles between the desktop and your open windows.
- **Task View** opens Windows Task View to switch windows and virtual desktops.
- **Touch keyboard** opens the Windows touch keyboard.
- **Notification center** opens Windows notifications.
- **Tray icons** shows pinned notification area icons and gives you access to the searchable **Tray overflow**. Choose **Show on dock** or **Move to tray overflow** from an icon's context menu. Ctrl+Shift+O opens its native Windows menu.

New tray icons start in **Tray overflow** by default. In **Manage tray icons**, change **Default placement** for unconfigured icons or use **Show all on dock** and **Hide all in overflow** to reset placement for every icon. Windows-registered icons keep their individual placement across app and Explorer restarts. The page labels name-based matches and session-only choices when Explorer only provides accessible names.

Use **Open Windows hidden icons** to discover additional icons in Explorer's overflow. **Focus Windows notification area** moves keyboard focus to the native tray if the overflow button is unavailable.

## Report a problem

Open **Report a problem** from System Center or from its Command Palette context menu. Enable **Detailed logging** to capture extra activity while reproducing a problem. The setting resets when the extension restarts.

## Development

For setup, builds, testing, and packaging, see the [development guide](docs/dev/README.md).

To report a bug, suggest a feature, or submit a pull request, see the [contributing guide](CONTRIBUTING.md). Report vulnerabilities privately using the [security policy](SECURITY.md).

## License

See the [Apache License 2.0](LICENSE.txt) and [third-party notices](NOTICE.md).

## Author

[Jiří Polášek](https://jiripolasek.com)
