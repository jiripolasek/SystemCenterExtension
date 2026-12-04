import type { PaletteIcon } from "./palette-icons";
import { demoNetwork, layouts, notificationCount, onDock, scenes, trayApps, type DesktopDemo } from "./hero-dock";

interface PreviewAction {
  icon: PaletteIcon;
  title: string;
  target?: string;
  change?: () => string;
}

export interface PreviewRow extends PreviewAction {
  subtitle?: string;
  action?: string;
  tags?: { text: string; icon?: PaletteIcon }[];
  more?: (PreviewAction & { separator?: boolean })[];
}

interface Group {
  title: string;
  rows: PreviewRow[];
}

export interface PreviewPage {
  title: string;
  icon: PaletteIcon;
  band?: string;
  search?: string;
  groups?: Group[];
  receipt?: string;
}

const row = (icon: PaletteIcon, title: string, subtitle = "", options: Pick<PreviewRow, "action" | "target" | "tags" | "more" | "change"> = {}): PreviewRow =>
  ({ icon, title, subtitle, ...options });
const group = (title: string, ...rows: PreviewRow[]): Group => ({ title, rows });
const tag = (text: string, icon?: PaletteIcon) => ({ text, icon });
const menu = (icon: PaletteIcon, title: string, separator = false) => ({ icon, title, separator });

const networks = [
  { id: "studio", name: demoNetwork.ssid, signal: 96, icon: "wifiConnected", connected: true, secure: true, saved: true },
  { id: "guest", name: "Courtyard Guest", signal: 78, icon: "wifiMedium", connected: false, secure: false, saved: false },
  { id: "workshop", name: "Workshop 5G", signal: 53, icon: "wifiWeak", connected: false, secure: true, saved: false },
] as const;

function wifiExample(network: (typeof networks)[number]) {
  const { id, name, signal, icon, connected, secure, saved } = network;
  const target = "wifi-" + id;
  const state = connected ? "connected" : secure ? "password required" : "open";
  const tags = [tag(signal + "%", icon), tag(secure ? "Secure" : "Open", secure ? "lock" : icon)];
  if (connected) tags.push(tag("Connected", "connect"));
  if (saved) tags.push(tag("Saved", "checked"));
  const connection = connected ? "Disconnect" : "Connect";
  const actions = [
    row(connected ? "disconnect" : secure ? "lock" : "connect", connection,
      connected ? "Disconnect from " + name : secure ? "Enter the password for " + name : "Join " + name, { action: connection }),
  ];
  if (saved) actions.push(row("settings", "Forget", "Remove the saved profile for " + name));
  actions.push(row("settings", "Settings", "Open Wi-Fi settings"), row("settings", "Known networks"), row("refresh", "Rescan"));
  const page: PreviewPage = {
    title: name, icon, band: "network", search: "Search actions for " + name,
    groups: [group("Actions", ...actions), group("Overview",
      row(icon, "SSID", name), row(connected ? "connect" : icon, "Status", connected ? "Connected" : secure ? "Password required" : "Available"),
      row(icon, "Signal", signal + "% signal"), row(secure ? "lock" : icon, "Security", secure ? "Secured network" : "Open network"),
      row(saved ? "checked" : "unchecked", "Saved profile", saved ? "Saved in Windows" : "Not saved"))],
  };
  return { target, page, item: row(icon, name, signal + "% signal, " + state,
    { target, action: "Network options", tags, more: [menu(connected ? "disconnect" : secure ? "lock" : "connect", connection), ...(saved ? [menu("settings", "Forget")] : []),
      menu("settings", "Settings", true), menu("wifiOn", "Toggle Wi-Fi", true), menu("airplane", "Toggle airplane mode")] }) };
}

function bluetoothExample(id: string, name: string, icon: PaletteIcon, technology: string, connected: boolean, battery?: number, paired = true) {
  const target = "bt-" + id;
  const status = connected ? "Connected" : paired ? "Paired" : "Detected";
  const levelIcon = battery === 82 ? "battery" : "batteryKeyboard";
  const overview = [row(icon, "Device", name)];
  if (battery !== undefined) overview.push(row(levelIcon, "Battery", battery + (connected ? "%" : "% last known")));
  overview.push(row(connected ? "checked" : "unchecked", "Connection", connected ? "Connected" : "Not connected"),
    row(paired ? "checked" : "unchecked", "Paired", paired ? "Paired with this PC" : "Not paired"),
    row("bluetooth", "Technology", technology), row("bluetooth", "Details", status), row("bluetooth", "Bluetooth radio", "On"));
  const page: PreviewPage = {
    title: name, icon, band: "bluetooth", search: "Search actions for " + name,
    groups: [group("Actions", row("settings", "Settings", "Open Bluetooth settings", { action: "Bluetooth settings" }),
      row("settings", "Devices panel", "Open the classic Devices and Printers panel")), group("Overview", ...overview)],
  };
  return { target, page, item: row(icon, name, status + " - " + technology, { target, action: "Device options",
    tags: connected && battery !== undefined ? [tag(battery + "%", levelIcon)] : [], more: [menu("settings", "Settings"), menu("settings", "Devices panel", true)] }) };
}

function meter(percent: number) {
  const filled = Math.round(percent / 10);
  return tag(("\u25fc\ufe0e").repeat(filled) + ("\u25fb\ufe0e").repeat(10 - filled));
}

function trayPages(demo: DesktopDemo): Record<string, PreviewPage> {
  const pinned = trayApps.filter((app) => onDock(demo, app.icon));
  const hidden = trayApps.filter((app) => !onDock(demo, app.icon));
  const manage = row("settings", "Manage tray icons", "", { target: "tray-manage" });
  const windowsOverflow = row("notifications", "Open Windows hidden icons", "", { action: "Show hidden icons", target: "windows-overflow" });
  type App = (typeof trayApps)[number];
  function move(app: App) {
    const show = !onDock(demo, app.icon);
    return () => {
      demo.placements.set(app.icon, show);
      return app.name + (show ? " is now on the Dock." : " moved to tray overflow.");
    };
  }
  function appRow(app: App) {
    const showing = onDock(demo, app.icon);
    return row(app.icon, app.name, "", { action: "Open tray icon", target: app.icon, more: [
      { ...menu("iconMenu", "Open tray icon menu"), target: app.icon + "-menu" },
      { ...menu(showing ? "tray" : "notifications", showing ? "Move to tray overflow" : "Show on dock"), change: move(app) },
      { ...menu("settings", manage.title), target: manage.target },
    ] });
  }
  function placement(app: App) {
    const showing = onDock(demo, app.icon);
    const explicit = demo.placements.has(app.icon);
    const subtitle = (showing ? "On dock" : "In tray overflow") + (explicit ? "" : " (default)");
    return row(app.icon, app.name, subtitle, { action: showing ? "Move to overflow" : "Show on dock", change: move(app),
      more: explicit ? [{ ...menu("refresh", "Use default placement"), change: () => {
        demo.placements.delete(app.icon);
        return app.name + " now uses the default placement.";
      } }] : [] });
  }
  function setDefault(show: boolean, all = false) {
    return () => {
      demo.defaultOnDock = show;
      if (all) demo.placements.clear();
      const location = show ? "on the Dock." : "in tray overflow.";
      return (all ? "All tray icons now appear " : "Unconfigured icons now appear ") + location;
    };
  }
  const overflow = row("tray", "Tray overflow", hidden.length + (hidden.length === 1 ? " hidden icon" : " hidden icons"),
    { action: "Show overflow", target: "tray-overflow", more: [{ ...menu("settings", manage.title), target: manage.target }] });
  const pages: Record<string, PreviewPage> = {
    tray: { title: "Notification area", icon: "notifications", band: "tray", search: "Search tray icons",
      groups: [group("", overflow, ...pinned.map(appRow))] },
    "tray-overflow": { title: "Tray overflow", icon: "tray", band: "tray", search: "Search tray icons",
      groups: [group("Tray icons", ...(hidden.length ? hidden.map(appRow) : [row("tray", "No running icons in overflow")])),
        group("Actions", manage, windowsOverflow)] },
    "tray-manage": { title: "Manage tray icons", icon: "settings", band: "tray", search: "Search tray icons",
      groups: [group("On dock", ...pinned.map(placement)), group("In tray overflow", ...hidden.map(placement)),
        group("Actions",
          row("settings", "Default placement", demo.defaultOnDock ? "Unconfigured icons appear on the dock" : "Unconfigured icons go to tray overflow",
            { action: demo.defaultOnDock ? "Default to overflow" : "Default to dock", change: setDefault(!demo.defaultOnDock) }),
          row("notifications", "Show all on dock", "Clear individual placements and set the default", { change: setDefault(true, true) }),
          row("tray", "Hide all in overflow", "Clear individual placements and set the default", { change: setDefault(false, true) }), windowsOverflow)] },
    "windows-overflow": { title: windowsOverflow.title, icon: "notifications", band: "tray", receipt: "Opens the hidden icons on the Windows taskbar." },
  };
  for (const app of trayApps) {
    pages[app.icon] = { title: app.name, icon: app.icon, band: "tray", receipt: "Opens " + app.name + " from its tray icon." };
    pages[app.icon + "-menu"] = { title: app.name, icon: app.icon, band: "tray", receipt: "Opens the tray menu provided by " + app.name + "." };
  }
  return pages;
}

function languagePage(demo: DesktopDemo): PreviewPage {
  function switchTo(layout: DesktopDemo["layout"]) {
    return () => {
      demo.layout = layout;
      return layout.name + " is the active keyboard layout in this preview.";
    };
  }
  const active = demo.layout;
  const next = layouts[(layouts.indexOf(active) + 1) % layouts.length];
  return { title: "Input language", icon: active.icon, band: "language", search: "Search input languages", groups: [
    group("Installed Layouts", ...layouts.map((layout) => row(layout === active ? layout.activeIcon : layout.icon, layout.name,
      (layout === active ? "Active now - " : "") + layout.language, { action: "Switch layout", change: switchTo(layout) }))),
    group("Overview", row(active.icon, "Current input language", active.indicator + " - " + active.name)),
    group("Actions", row("keyboard", "Next input language", "Win+Space", { change: switchTo(next) }),
      row("keyboardSettings", "Open language settings", "", { action: "Language settings" })),
  ] };
}

export function previewPages(sceneName: string, demo: DesktopDemo): Record<string, PreviewPage> {
  const scene = scenes.find((entry) => entry.name === sceneName) ?? scenes[0];
  const reading = (band: string) => scene.items.find((item) => item.band === band);
  const { localIp, publicIp } = demoNetwork;
  const volume = Number.parseInt(reading("volume")?.title ?? "75", 10);
  const headphones = reading("volume")?.subtitle.includes("Headphones") ?? false;
  const output = headphones ? "Headphones" : "Speakers";
  const volumeIcon = volume < 67 ? "volumeMedium" : "volumeHigh";
  const muted = reading("mic")?.title === "Muted";
  const battery = reading("power");
  const pluggedIn = battery?.icon !== "battery";
  const percent = Number.parseInt(battery?.title ?? "84", 10);
  const powerSource = pluggedIn ? "Plugged in" : "On battery";
  const batteryIcon = pluggedIn ? "batteryCharging" : "battery";
  const connectedCount = reading("bluetooth")?.title === "2" ? 2 : 1;
  const devices = [
    bluetoothExample("headphones", "Studio headphones", "headphones", "Classic", true, 82),
    bluetoothExample("keyboard", "Compact keyboard", "keyboard", "Low Energy", connectedCount === 2, 64),
    bluetoothExample("mouse", "Travel mouse", "mouse", "Low Energy", false),
  ];
  const nearby = bluetoothExample("speaker", "Courtyard speaker", "speaker", "Classic", false, undefined, false);
  const wifi = networks.map(wifiExample);
  const deviceActions = (discovering: boolean) => group("Actions",
    row("bluetoothOn", "Turn Bluetooth off", "On", { action: "Turn off" }),
    row("refresh", "Refresh paired devices", "", { action: "Refresh paired" }),
    row("bluetooth", discovering ? "Scan for nearby devices again" : "Find nearby devices", "Unpaired devices", { target: "bluetooth-nearby", action: "Scan nearby" }),
    ...(discovering ? [row("bluetooth", "Hide nearby devices", "", { target: "bluetooth", action: "Hide nearby" })] : []),
    row("settings", "Open Bluetooth settings", "", { action: "Bluetooth settings" }));
  const mainDevices = group("Devices", ...devices.map((device) => device.item));
  const options = (target: string, action = "Open") => ({ target, action });
  const pages: Record<string, PreviewPage> = {
    ...trayPages(demo),
    language: languagePage(demo),
    home: {
      title: "Home", icon: "launcher", search: "Search commands...", groups: [group("",
        row("system", "Quick controls", "", options("quick", "Open quick controls")),
        row("wifi", "Browse Wi-Fi networks...", "", options("network", "Browse networks")),
        row("bluetooth", "Browse Bluetooth devices...", "", options("bluetooth", "Browse devices")),
        row("mixer", "Open volume mixer", "", options("mixer")), row("cast", "Open Cast"),
        row("powerBalancedCurrent", "Set power mode - Balanced", "Current - " + powerSource, { action: "Set mode" }))],
    },
    quick: {
      title: "Quick controls", icon: "system", band: "quick", search: "Search quick controls", groups: [group("",
        row("accessibility", "Accessibility", "Open Windows accessibility controls"),
        row(batteryIcon, "Battery & power", "View power status and change power modes", { ...options("power"), tags: [tag(percent + "%")] }),
        row("bluetooth", "Bluetooth devices", "", { ...options("bluetooth"), tags: [tag(connectedCount === 1 ? "1 device connected" : "2 devices connected")] }),
        row("project", "Cast & projection", "", options("cast")), row(demo.layout.icon, "Input language", "", { ...options("language", "Choose layout"), tags: [tag(demo.layout.indicator)] }),
        row("localIp", "Local IP", "Copy your current local IP address", { ...options("ip", "Copy local IP address"), tags: [tag(localIp)] }),
        row(muted ? "micOff" : "mic", "Microphone mute", "", { ...options("mic"), tags: [tag(muted ? "Muted" : "Unmuted")] }),
        row("notifications", "Notification center", "Open notification center", options("notifications")),
        row("globe", "Public IP", "Copy or refresh your public IP address", { ...options("public-ip"), tags: [tag(publicIp)] }),
        row("desktop", "Show desktop", "Select again to restore windows", options("desktop")),
        row("systemMenu", "System menu", "Open system tools, folders, and power actions", options("system-menu")), row("task", "Task View", "", options("task-view")),
        row("keyboard", "Touch keyboard"), row("tray", "Tray icons", "Open or manage tray icons", options("tray")),
        row(volumeIcon, "Volume & mixer", "Adjust volume, mix app audio, and switch devices", { ...options("volume"), tags: [tag(volume + "%")] }),
        row("wifi", "Wi-Fi & network", "Browse Wi-Fi networks and manage connections", { ...options("network"), tags: [tag("Wi-Fi connected")] }),
        row("volumeHigh", "Volume", "", options("volume-commands", "Open volume controls")))],
    },
    "system-menu": {
      title: "System", icon: "systemMenu", band: "system-menu", search: "Search system tools, folders and actions", groups: [
        group("Tools",
          row("settings", "Windows Settings", "", { action: "Open" }),
          row("taskManager", "Task Manager", "", { action: "Open" })),
        group("Power",
          row("sleep", "Sleep"), row("hibernate", "Hibernate", "Save your session to disk and power down"),
          row("power", "Shut down"), row("restart", "Restart")),
        group("Session",
          row("lock", "Lock", "Lock this session and keep your apps open"),
          row("users", "Switch user", "See signed-in and local users and choose an account at sign-in", { action: "Choose user" }),
          row("signOut", "Sign out")),
        group("Folders",
          row("computer", "This PC", "", { action: "Open" }), row("home", "Home folder", "Open your user profile", { action: "Open" }),
          row("drive", "Drives", "Browse drive letters and volumes mounted in folders", { action: "Browse drives" }),
          row("documents", "Documents", "", { action: "Open" }), row("pictures", "Pictures", "", { action: "Open" })),
        group("Maintenance",
          row("restart", "Restart Windows Explorer", "Restart the desktop and taskbar"), row("wifi", "Flush DNS cache"),
          row("delete", "Clean temporary files", "Delete old files in your local Temp folder"), row("refresh", "Rebuild icon and thumbnail caches"),
          row("taskManager", "Reduce memory usage", "Trim the working sets of your apps"),
          row("displaySettings", "Reset graphics driver", "Send the Windows graphics recovery shortcut")),
      ],
    },
    network: {
      title: "Wi-Fi & network", icon: "wifi", band: "network", search: "Search networks", groups: [
        group("Connection", row("copy", "Local IP address", localIp + " - Wi-Fi", { action: "Copy IP address" }),
          row("copy", "Public IP address", "Look up your address using an external provider", { action: "Copy public IP address", more: [menu("settings", "Public IP lookup settings")] }),
          row("wifi", "Adapter link speed", "866 Mbps - Wi-Fi"), row("speed", "Internet speed test", "Open Cloudflare Speed Test in your browser", { action: "Open speed test" })),
        group("VPN", row("vpn", "Connect VPN...", "Choose a saved Windows VPN profile", options("vpn-connect", "Choose VPN")),
          row("vpn", "Disconnect VPN...", "Choose an active Windows VPN connection", options("vpn-disconnect", "Choose VPN"))),
        group("Active Adapters", row("wifi", "Wi-Fi", "Wi-Fi, " + localIp, { ...options("adapter", "Adapter options"), tags: [tag("Wi-Fi", "wifi"), tag("Current connection", "checked")] })),
        group("Nearby Wi-Fi", ...wifi.map((network) => network.item)),
        group("Actions", row("wifiOn", "Turn Wi-Fi off", "On", { action: "Turn off" }), row("refresh", "Rescan Wi-Fi"),
          row("settings", "Open Wi-Fi settings", "", { action: "Wi-Fi settings" }), row("settings", "Manage known networks", "", { action: "Known networks" })),
      ],
    },
    adapter: {
      title: "Wi-Fi", icon: "wifi", band: "network", search: "Search actions for Wi-Fi", groups: [
        group("Actions", row("copy", "Copy info", "Copy IP, MAC, gateway, and DNS details"), row("settings", "Settings", "Open network settings"),
          row("settings", "Connections", "Open the classic Network Connections panel")),
        group("Overview", row("wifi", "Adapter", "Wi-Fi"), row("wifi", "Type", "Wi-Fi"), row("wifi", "Adapter link speed", "866 Mbps"),
          row("checked", "Connection", "Current Windows connection")),
        group("Network Info", row("copy", "MAC", "02-00-00-00-00-24"), row("wifi", "IPv4", localIp), row("wifi", "Gateway", "192.168.1.1"), row("wifi", "DNS", "192.168.1.1")),
      ],
    },
    bluetooth: { title: "Bluetooth devices", icon: "bluetooth", band: "bluetooth", search: "Search Bluetooth devices", groups: [mainDevices, deviceActions(false)] },
    "bluetooth-nearby": { title: "Bluetooth devices", icon: "bluetooth", band: "bluetooth", search: "Search Bluetooth devices",
      groups: [mainDevices, group("New Devices", nearby.item), deviceActions(true)] },
    volume: {
      title: "Volume & mixer", icon: volumeIcon, band: "volume", search: "Search audio controls", groups: [
        group("Volume", row(volumeIcon, "Master volume", volume + "% - " + output, { action: "Mute", tags: [meter(volume)] }),
          row("volumeHigh", "Volume up", "5 percentage points", { action: "Raise volume" }), row("volumeDown", "Volume down", "5 percentage points", { action: "Lower volume" })),
        group("Output devices", row(headphones ? "speaker" : "speakerCurrent", "Speakers", headphones ? "Use for media and calls" : "Default for media and calls", { action: "Media and calls" }),
          row(headphones ? "headphonesCurrent" : "headphonesOutput", "Headphones", headphones ? "Default for media and calls" : "Use for media and calls", { action: "Media and calls" })),
        group("Input devices", row("micCurrent", "USB microphone", "Default for media and calls", { action: "Media and calls" })),
        group("Tools", row("mixer", "Open volume mixer", "", options("mixer")), row("settings", "Open sound settings", "", { action: "Sound settings" })),
      ],
    },
    mixer: {
      title: "Volume mixer", icon: "mixer", band: "volume", search: "Search the volume mixer", groups: [
        group("", row("mixer", "System sounds", "Windows did not report a playback session."),
          row("mixer", "No app playback sessions", "Apps appear here when they open an audio output.")),
        group("Mixer controls", row(volumeIcon, "Master volume", volume + "% - " + output, { action: "Mute", tags: [meter(volume)] }),
          row("mixer", "Open Windows volume mixer", "", { action: "Windows mixer" })),
      ],
    },
    "volume-commands": {
      title: "Volume", icon: "volumeHigh", band: "volume", search: "Search volume commands", groups: [
        group("", row(volumeIcon, "Toggle speaker mute"), row("mixer", "Toggle app mute"), row("mixer", "Set current app volume..."),
          row("volumeHigh", "Volume up", "5 percentage points"), row("volumeDown", "Volume down", "5 percentage points"), row("mixer", "Set volume...")),
      ],
    },
    cast: {
      title: "Cast & projection", icon: "project", band: "cast", search: "Search displays, projection, and presentation", groups: [
        group("Panels", row("cast", "Open Cast"), row("project", "Open Project")),
        group("Display Switch", row("pcOnly", "PC screen only"), row("duplicate", "Duplicate displays"), row("extend", "Extend displays"), row("second", "Second screen only")),
        group("HDR", row("hdrOff", "HDR for Display 1", "Unsupported in this configuration")),
        group("Presentation", row("present", "Start presentation mode", "Off. Apply your Windows presentation settings and keep the PC awake.", { action: "Start presentation" })),
        group("Monitor power", row("displayOff", "Turn off monitors", "Move the mouse or press a key to wake.", { action: "Turn off displays" })),
        group("Desktop", row("desktopIcons", "Toggle desktop icons", "Visible"), row("desktop", "Show desktop", "Select again to restore windows", options("desktop")),
          row("task", "Open Task View", "", options("task-view"))),
        group("Tools", row("displaySettings", "Display settings"), row("settings", "Projecting to this PC settings", "", { action: "Projection settings" })),
      ],
    },
    power: {
      title: "Battery & power", icon: batteryIcon, band: "power", search: "Search battery and power controls", groups: [
        group("Power Modes", row("powerEfficiency", "Best power efficiency", powerSource, { action: "Set mode" }),
          row("powerBalancedCurrent", "Balanced", "Current - " + powerSource, { action: "Set mode" }), row("powerPerformance", "Best performance", powerSource, { action: "Set mode" })),
        group("Overview", row("powerBalanced", "Active power plan", "Balanced"), row(batteryIcon, "Battery", percent + "% - " + (pluggedIn ? "Charging" : "On battery"), { tags: [meter(percent)] }),
          row("battery", "Peripheral batteries", "Check Logitech Unifying devices"), row("energySaver", "Energy saver", "Off", { action: "Turn on" })),
        group("Actions", row("settings", "Open power & sleep settings", "", { action: "Power settings" })),
      ],
    },
    ip: { title: "Copy local IP address", icon: "localIp", band: "ip", receipt: "Copies " + localIp + " to the clipboard in Windows." },
    "public-ip": { title: "Copy public IP address", icon: "globe", band: "public-ip", receipt: "Copies the last public address, " + publicIp + ", to the clipboard in Windows." },
    mic: { title: muted ? "Unmute microphone" : "Mute microphone", icon: muted ? "mic" : "micOff", band: "mic",
      receipt: muted ? "Unmutes the default USB microphone in Windows." : "Mutes the default USB microphone in Windows." },
    desktop: { title: "Show desktop", icon: "desktop", band: "desktop", receipt: "Shows the Windows desktop. Select it again to restore your windows." },
    "task-view": { title: "Open Task View", icon: "task", band: "task-view", receipt: "Opens Windows Task View to switch windows or virtual desktops." },
    notifications: { title: "Open notification center", icon: "notifications", band: "notifications",
      receipt: "Opens Windows notification center with " + notificationCount(scene.notifications) + "." },
  };
  for (const example of [...wifi, ...devices, nearby]) pages[example.target] = example.page;
  for (const connect of [true, false]) {
    const title = connect ? "Connect VPN..." : "Disconnect VPN...";
    pages[connect ? "vpn-connect" : "vpn-disconnect"] = { title, icon: "vpn", band: "network", search: "Search VPN connections", groups: [
      group("", row("vpn", connect ? "No VPN profiles available to connect" : "No active VPN connections"), row("settings", "Open VPN settings")),
    ] };
  }
  return pages;
}
