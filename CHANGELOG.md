# Changelog

## [0.4.0] - Unreleased

- **Reconnect VPN** shows the count and opens a picker when two or more saved VPNs have dropped. With only one disconnected, it shows that VPN's name and reconnects it directly. The subtitle and action update while the search is open, and the command disappears when all dropped VPNs reconnect.
- To restart an active VPN connection, open **Disconnect VPN...** and choose **Reconnect** from the saved profile's context menu. System Center waits for Windows to disconnect before dialing the same profile again.
- The **Connect VPN...** and **Disconnect VPN...** lists refresh when Windows reports a connection change. If you start a second VPN action while the first is running, System Center tells you one is already in progress.

*Upgrading from 0.2.0:*
- If a pinned command appears twice on Home, unpin the old entry and pin the remaining one.
- If an alias or keyboard shortcut stops working, reassign it to the current command.

## [0.2.0] - 2026-12-05

First public release of System Center for PowerToys Command Palette. Search for Windows controls from Command Palette Home or browse them in System Center.

- Set exact volume levels and switch speakers or microphones. Adjust per-app volume, mute apps, route their audio to specific devices, and see which apps are using the default microphone.
- Connect to Wi-Fi, manage saved networks, browse paired and nearby Bluetooth devices, and check battery levels on supported Bluetooth devices. Manage Windows VPN connections, mobile hotspot, and airplane mode. Copy local IP addresses or opt in to public IP lookups.
- Open Cast, switch projection modes, and control HDR, brightness, and Night light. Preview refresh rates with automatic rollback unless you confirm the new rate. Show the desktop or open Task View.
- Check battery health, open the Windows battery report, choose power modes for plugged-in and battery use, and manage Energy saver or Battery saver on supported devices.
- Use accessibility controls such as Live captions, Magnifier, and Narrator. Manage camera and microphone access, switch keyboard layouts, or open the touch keyboard.
- Lock, sleep, restart, shut down, sign out, or switch users. Browse drives, safely eject USB disks, and run maintenance commands such as flushing the DNS cache or restarting Windows Explorer.
- Pin commands and pages to the Command Palette dock. Open searchable Quick controls, see live volume, microphone, and network status, and access Windows notifications and tray icons. Choose which tray icons appear on the dock or in overflow.

System Center targets Windows 10 build 19041 or later on x64 and ARM64. Available controls depend on your Windows version and hardware.
