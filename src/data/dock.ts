// Rows in dock-icons.png, from top to bottom.
const iconRows = [
  "accessibility", "airplane", "balanced", "battery", "bluetooth", "brightness",
  "captions", "desktop", "display", "documents", "drive", "eject",
  "extend", "globe", "hdr", "headphones", "hotspot", "keyboard",
  "language", "lock", "mic", "mic-device", "mixer", "mute",
  "notifications", "power", "projection", "speakers", "system-center", "system-menu",
  "task-manager", "task-view", "tray", "users", "volume", "volume-down",
  "vpn", "wifi", "wired",
  "duplicate", "pc-screen-only", "second-screen-only",
] as const;

type IconName = typeof iconRows[number];

export function iconRow(icon: IconName) {
  return iconRows.indexOf(icon);
}

interface ShowcaseEntry {
  title: string;
  icon: IconName;
  description: string;
}

interface DockItem extends ShowcaseEntry {
  home: string;
  note?: string;
}

interface DockBand extends DockItem {
  id: string;
}

export const bandGroups: { title: string; bands: DockBand[] }[] = [
  {
    title: "Audio",
    bands: [
      {
        id: "mic",
        title: "Microphone mute",
        icon: "mic",
        description: "Mute or unmute the default microphone. Hover to see which apps are using it.",
        home: "Toggle microphone mute",
      },
      {
        id: "volume",
        title: "Volume & mixer",
        icon: "volume",
        description: "See the default output, volume and mute state as they change.",
        home: "Open volume mixer",
      },
    ],
  },
  {
    title: "Network & Bluetooth",
    bands: [
      {
        id: "network",
        title: "Wi-Fi & network",
        icon: "wifi",
        description: "Open network controls and browse nearby Wi-Fi networks.",
        home: "Browse Wi-Fi networks...",
      },
      {
        id: "bluetooth",
        title: "Bluetooth devices",
        icon: "bluetooth",
        description: "Open Bluetooth devices to see their connection and available battery information.",
        home: "Browse Bluetooth devices...",
      },
      {
        id: "ip",
        title: "Local IP",
        icon: "wired",
        description: "See the current local IP address and click to copy it.",
        home: "Copy local IP address",
      },
      {
        id: "public-ip",
        title: "Public IP",
        icon: "globe",
        description: "See and copy the last public address retrieved from your chosen provider.",
        home: "Copy public IP address",
      },
    ],
  },
  {
    title: "Desktop & displays",
    bands: [
      {
        id: "desktop",
        title: "Show desktop",
        icon: "desktop",
        description: "Switch between the desktop and your open windows.",
        home: "Show desktop",
      },
      {
        id: "task-view",
        title: "Task View",
        icon: "task-view",
        description: "Open Task View to switch windows or virtual desktops.",
        home: "Open Task View",
      },
      {
        id: "cast",
        title: "Cast & projection",
        icon: "projection",
        description: "Open display controls. The band menu also opens Windows Cast or Project.",
        home: "Open Cast",
      },
    ],
  },
  {
    title: "Input & accessibility",
    bands: [
      {
        id: "language",
        title: "Input language",
        icon: "language",
        description: "See the active input language and switch layouts.",
        home: "Switch input language...",
      },
      {
        id: "keyboard",
        title: "Touch keyboard",
        icon: "keyboard",
        description: "Open the Windows touch keyboard.",
        home: "Open touch keyboard",
      },
      {
        id: "accessibility",
        title: "Accessibility",
        icon: "accessibility",
        description: "Open accessibility controls for features such as Magnifier and live captions.",
        home: "Toggle live captions",
      },
    ],
  },
  {
    title: "Tray & notifications",
    bands: [
      {
        id: "tray",
        title: "Tray icons",
        icon: "tray",
        description: "Show individual app icons together in one band. Use Show on dock on a tray icon to add it to the strip.",
        home: "Manage tray icons for the Dock...",
      },
      {
        id: "notifications",
        title: "Notification center",
        icon: "notifications",
        description: "Open Windows notifications.",
        home: "Open notification center",
      },
    ],
  },
  {
    title: "System & power",
    bands: [
      {
        id: "power",
        title: "Battery & power",
        icon: "battery",
        description: "See battery charge and power source, then open power controls.",
        home: "Show battery health",
      },
      {
        id: "system-menu",
        title: "System menu",
        icon: "system-menu",
        description: "Open Windows tools, folders and power actions.",
        home: "System Center",
        note: "Open System. You can also add System menu from Add band.",
      },
      {
        id: "quick",
        title: "Quick controls",
        icon: "system-center",
        description: "Search common Dock controls such as Wi-Fi, volume, and power.",
        home: "Quick controls",
      },
    ],
  },
];

export const individualItems: DockItem[] = [
  {
    title: "Browse drives",
    icon: "drive",
    description: "Browse mounted drives and open one in File Explorer.",
    home: "System Center",
    note: "Open System, then use Pin to Dock on Drives.",
  },
  {
    title: "Choose a power mode",
    icon: "power",
    description: "Open the power mode picker.",
    home: "Set power mode",
    note: "Home lists supported modes by name. The Battery & power band menu also offers the picker.",
  },
  {
    title: "Desk microphone",
    icon: "mic-device",
    description: "Make this microphone the input for media and calls.",
    home: "Switch microphone...",
    note: "Open the picker and pin the microphone you use at your desk.",
  },
  {
    title: "Documents folder",
    icon: "documents",
    description: "Open your Documents folder in File Explorer.",
    home: "System Center",
    note: "Open System and pin Documents from the Folders section.",
  },
  {
    title: "Eject a specific USB disk",
    icon: "eject",
    description: "Request safe removal of this USB disk. Windows checks that the same disk is connected.",
    home: "Eject USB drive",
    note: "On Home, pin the result with your disk's volume label or drive letter.",
  },
  {
    title: "Lock this PC",
    icon: "lock",
    description: "Lock your Windows session and keep your apps open.",
    home: "System Center",
    note: "Open System and pin Lock from the Session section.",
  },
  {
    title: "Open a specific drive",
    icon: "drive",
    description: "Open this mounted drive path in File Explorer.",
    home: "System Center",
    note: "Open System, then Drives. Pin the drive you want to open.",
  },
  {
    title: "Saved VPN profile",
    icon: "vpn",
    description: "Connect to this saved Windows VPN profile.",
    home: "Connect VPN...",
    note: "Pin the profile from the list of disconnected VPNs.",
  },
  {
    title: "Set a specific power mode",
    icon: "balanced",
    description: "Apply a power mode offered by this PC, such as Balanced.",
    home: "Set power mode",
    note: "On Home, pin the result that names your preferred mode.",
  },
  {
    title: "Switch user",
    icon: "users",
    description: "Open the account picker.",
    home: "System Center",
    note: "Open System, then use Pin to Dock on Switch user.",
  },
  {
    title: "Task Manager",
    icon: "task-manager",
    description: "Open Windows Task Manager.",
    home: "System Center",
    note: "Open System, then use Pin to Dock on Task Manager.",
  },
  {
    title: "Tray overflow",
    icon: "tray",
    description: "Open the list of notification-area icons in overflow.",
    home: "Manage tray icons for the Dock...",
    note: "Open the Tray icons band to pin Tray overflow.",
  },
  {
    title: "Your headphones",
    icon: "headphones",
    description: "Switch media and calls to these headphones in one click.",
    home: "Switch audio output...",
    note: "Open the picker, then choose Pin to Dock on your headphones.",
  },
];

export const paletteCommands: ShowcaseEntry[] = [
  {
    title: "Accessibility",
    icon: "accessibility",
    description: "Open Windows accessibility controls in System Center.",
  },
  {
    title: "Browse Bluetooth devices...",
    icon: "bluetooth",
    description: "See paired devices, connections, and available battery readings.",
  },
  {
    title: "Browse Wi-Fi networks...",
    icon: "wifi",
    description: "Browse nearby networks and manage Wi-Fi connections.",
  },
  {
    title: "Clean temporary files",
    icon: "documents",
    description: "Remove available files in your local Temp folder that are more than seven days old.",
  },
  {
    title: "Connect VPN...",
    icon: "vpn",
    description: "Choose a disconnected VPN profile to connect.",
  },
  {
    title: "Copy local IP address",
    icon: "wired",
    description: "Copy the IP address of your active network connection.",
  },
  {
    title: "Copy public IP address",
    icon: "globe",
    description: "Copy your public address using the lookup provider you choose.",
  },
  {
    title: "Disconnect VPN...",
    icon: "vpn",
    description: "Choose an active VPN connection to disconnect.",
  },
  {
    title: "Eject USB drive...",
    icon: "eject",
    description: "Choose a USB disk for safe removal, or search Home for its volume label or drive letter.",
  },
  {
    title: "Energy saver",
    icon: "battery",
    description: "Check the current state and open its settings. On older Windows versions, search for Battery saver.",
  },
  {
    title: "Flush DNS cache",
    icon: "globe",
    description: "Clear cached DNS lookups in Windows.",
  },
  {
    title: "Manage tray icons for the Dock...",
    icon: "tray",
    description: "Choose which app icons appear in the Tray icons band.",
  },
  {
    title: "Next input language",
    icon: "language",
    description: "Switch to the next installed input language.",
  },
  {
    title: "Open Cast",
    icon: "projection",
    description: "Open the Windows panel for connecting to a wireless display.",
  },
  {
    title: "Open notification center",
    icon: "notifications",
    description: "Open your Windows notifications.",
  },
  {
    title: "Open Project",
    icon: "projection",
    description: "Open the Windows panel for choosing a display layout.",
  },
  {
    title: "Open Task View",
    icon: "task-view",
    description: "Switch between windows and virtual desktops.",
  },
  {
    title: "Open touch keyboard",
    icon: "keyboard",
    description: "Bring up the Windows touch keyboard.",
  },
  {
    title: "Open volume mixer",
    icon: "mixer",
    description: "Open the mixer to adjust individual apps and their audio devices.",
  },
  {
    title: "Quick controls",
    icon: "system-center",
    description: "Browse the Dock controls from your enabled providers.",
  },
  {
    title: "Rebuild icon and thumbnail caches",
    icon: "desktop",
    description: "Rebuild the images Windows uses for file icons and thumbnails.",
  },
  {
    title: "Reduce memory usage",
    icon: "task-manager",
    description: "Trim the working sets of accessible apps in your session.",
  },
  {
    title: "Reset graphics driver",
    icon: "display",
    description: "Send the Windows graphics recovery shortcut.",
  },
  {
    title: "Set current app volume...",
    icon: "mixer",
    description: "Set the volume of the app you were using before opening the palette.",
  },
  {
    title: "Set display brightness...",
    icon: "brightness",
    description: "Choose a brightness level for a supported display.",
  },
  {
    title: "Set display refresh rate...",
    icon: "display",
    description: "Choose a supported display refresh rate and preview the change.",
  },
  {
    title: "Set power mode",
    icon: "balanced",
    description: "Search for a mode such as Balanced. Home shows the modes available for your current power source.",
  },
  {
    title: "Set projection mode - Duplicate displays",
    icon: "duplicate",
    description: "Show the same desktop on the connected displays.",
  },
  {
    title: "Set projection mode - Extend displays",
    icon: "extend",
    description: "Extend the desktop across the connected displays.",
  },
  {
    title: "Set projection mode - PC screen only",
    icon: "pc-screen-only",
    description: "Use the PC screen on its own.",
  },
  {
    title: "Set projection mode - Second screen only",
    icon: "second-screen-only",
    description: "Use the external display on its own.",
  },
  {
    title: "Set volume...",
    icon: "volume",
    description: "Set the default output volume to an exact percentage.",
  },
  {
    title: "Share current Wi-Fi...",
    icon: "wifi",
    description: "Open the network settings where supported Windows versions can show a sharing QR code.",
  },
  {
    title: "Show battery health",
    icon: "battery",
    description: "Open the battery health and capacity details.",
  },
  {
    title: "Show desktop",
    icon: "desktop",
    description: "Switch between the desktop and your open windows.",
  },
  {
    title: "Switch audio output...",
    icon: "speakers",
    description: "Choose the default output for media and calls.",
  },
  {
    title: "Switch input language...",
    icon: "language",
    description: "Choose an installed keyboard layout.",
  },
  {
    title: "Switch microphone...",
    icon: "mic-device",
    description: "Choose which microphone to use.",
  },
  {
    title: "System",
    icon: "system-menu",
    description: "Browse Windows tools, drives, folders, and session actions.",
  },
  {
    title: "System Center",
    icon: "system-center",
    description: "Open the full System Center overview.",
  },
  {
    title: "Test microphone",
    icon: "mic-device",
    description: "Open Windows Sound settings to test your default microphone.",
  },
  {
    title: "Toggle airplane mode",
    icon: "airplane",
    description: "Turn airplane mode on or off.",
  },
  {
    title: "Toggle app mute",
    icon: "mute",
    description: "Mute or unmute the app you were using before opening the palette.",
  },
  {
    title: "Toggle Bluetooth",
    icon: "bluetooth",
    description: "Turn Bluetooth on or off when the radio supports switching.",
  },
  {
    title: "Toggle camera access",
    icon: "lock",
    description: "Change device-wide camera access in Windows privacy settings.",
  },
  {
    title: "Toggle camera access for this user",
    icon: "lock",
    description: "Change camera access for apps in your Windows account.",
  },
  {
    title: "Toggle desktop icons",
    icon: "desktop",
    description: "Show or hide the icons on your desktop.",
  },
  {
    title: "Toggle HDR",
    icon: "hdr",
    description: "Toggle HDR on a single supported display. With several supported displays, choose one first.",
  },
  {
    title: "Toggle live captions",
    icon: "captions",
    description: "Turn Windows live captions on or off.",
  },
  {
    title: "Toggle microphone access for this user",
    icon: "mic-device",
    description: "Change microphone access for apps in your Windows account.",
  },
  {
    title: "Toggle microphone mute",
    icon: "mic",
    description: "Mute or unmute your default microphone.",
  },
  {
    title: "Toggle mobile hotspot",
    icon: "hotspot",
    description: "Turn the Windows mobile hotspot on or off.",
  },
  {
    title: "Toggle night light",
    icon: "brightness",
    description: "Turn the Windows night light setting on or off.",
  },
  {
    title: "Toggle presentation mode",
    icon: "projection",
    description: "Turn Windows presentation mode on or off.",
  },
  {
    title: "Toggle speaker mute",
    icon: "mute",
    description: "Mute or unmute the default audio output.",
  },
  {
    title: "Toggle Wi-Fi",
    icon: "wifi",
    description: "Turn the Wi-Fi radio on or off.",
  },
  {
    title: "Turn off displays",
    icon: "display",
    description: "Turn off the monitors until the next mouse or keyboard input.",
  },
  {
    title: "Volume down",
    icon: "volume-down",
    description: "Lower the default output volume by five percentage points.",
  },
  {
    title: "Volume up",
    icon: "volume",
    description: "Raise the default output volume by five percentage points.",
  },
  {
    title: "Which apps are using my microphone?",
    icon: "mic",
    description: "See which apps are using the default microphone.",
  },
];
