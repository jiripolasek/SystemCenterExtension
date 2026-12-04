// Rows in the 2x artwork, in the same order as the native Dock icons.
export const iconRows = {
  launcher: 0, quick: 1, desktop: 2, task: 3,
  volumeHigh: 4, volumeMedium: 5, mic: 6, micOff: 7,
  bluetooth: 8, wifi: 9, localIp: 10, systemMenu: 11,
  notify: 12, cast: 13, battery: 14, batteryCharging: 15,
  tray: 16, everything: 17, powerToys: 18, screenToGif: 19, eng: 20, ces: 21,
} as const;

export const shortcuts = [
  { icon: "systemMenu", band: "system-menu", name: "System menu" },
  { icon: "quick", band: "quick", name: "Quick controls" },
  { icon: "task", band: "task-view", name: "Task View" },
] as const;

export const demoNetwork = {
  ssid: "Studio Wi-Fi",
  localIp: "192.168.1.24",
  publicIp: "203.0.113.42",
} as const;

export const trayApps = [
  { icon: "everything", name: "Everything" },
  { icon: "powerToys", name: "PowerToys" },
  { icon: "screenToGif", name: "ScreenToGif" },
] as const;

export const layouts = [
  { icon: "eng", activeIcon: "engActive", indicator: "ENG", name: "US", language: "English (United States)" },
  { icon: "ces", activeIcon: "cesActive", indicator: "CES", name: "Czech", language: "Czech (Czechia)" },
] as const;

type TrayIcon = (typeof trayApps)[number]["icon"];
export interface DesktopDemo {
  layout: (typeof layouts)[number];
  defaultOnDock: boolean;
  placements: Map<TrayIcon, boolean>;
}

export function createDesktopDemo(): DesktopDemo {
  return { layout: layouts[0], defaultOnDock: false, placements: new Map([["powerToys", true], ["screenToGif", true]]) };
}

export function onDock(demo: DesktopDemo, icon: TrayIcon) {
  return demo.placements.get(icon) ?? demo.defaultOnDock;
}

export function trayOverflowLabel(demo: DesktopDemo) {
  const count = trayApps.filter((app) => !onDock(demo, app.icon)).length;
  return "Tray overflow\n" + count + (count === 1 ? " hidden icon" : " hidden icons");
}

export function languageLabel(demo: DesktopDemo) {
  return "Input language\n" + demo.layout.indicator + " - Keyboard - " + demo.layout.name;
}

export function notificationCount(count: number) {
  return count + (count === 1 ? " notification" : " notifications");
}

interface DockReading {
  band: "volume" | "mic" | "bluetooth" | "network" | "ip" | "power" | "cast" | "language";
  icon: keyof typeof iconRows;
  title: string;
  subtitle: string;
}

export const scenes: { name: string; items: DockReading[]; notifications: number; tray?: boolean; duration?: number }[] = [
  {
    name: "Recording a walkthrough",
    notifications: 2,
    tray: true,
    duration: 14000,
    items: [
      { band: "network", icon: "wifi", title: "Wi-Fi", subtitle: demoNetwork.ssid },
      { band: "volume", icon: "volumeMedium", title: "45%", subtitle: "Volume - Headphones" },
      { band: "mic", icon: "mic", title: "Unmuted", subtitle: "Microphone - Unmuted - In use by OBS Studio - USB microphone" },
      { band: "power", icon: "batteryCharging", title: "84%", subtitle: "Battery - Charging - Balanced" },
      { band: "language", icon: layouts[0].icon, title: layouts[0].indicator, subtitle: "Keyboard - " + layouts[0].name },
    ],
  },
  {
    name: "Connectivity",
    notifications: 2,
    items: [
      { band: "network", icon: "wifi", title: "Wi-Fi", subtitle: demoNetwork.ssid + " - " + demoNetwork.localIp },
      { band: "bluetooth", icon: "bluetooth", title: "1", subtitle: "Bluetooth - 1 device connected" },
      { band: "ip", icon: "localIp", title: demoNetwork.localIp, subtitle: "Local IP address" },
    ],
  },
  {
    name: "Audio",
    notifications: 3,
    items: [
      { band: "volume", icon: "volumeHigh", title: "75%", subtitle: "Volume - Speakers" },
      { band: "mic", icon: "mic", title: "Unmuted", subtitle: "Microphone - Unmuted - No active session - USB microphone" },
      { band: "bluetooth", icon: "bluetooth", title: "2", subtitle: "Bluetooth - 2 devices connected" },
    ],
  },
  {
    name: "Desktop and power",
    notifications: 1,
    items: [
      { band: "cast", icon: "cast", title: "Cast & projection", subtitle: "Cast, project, HDR, presentation mode, and monitor power" },
      { band: "power", icon: "batteryCharging", title: "84%", subtitle: "Battery - Charging - Balanced" },
      { band: "volume", icon: "volumeMedium", title: "45%", subtitle: "Volume - Headphones" },
    ],
  },
  {
    name: "On a call",
    notifications: 2,
    items: [
      { band: "mic", icon: "micOff", title: "Muted", subtitle: "Microphone - Muted - In use by Teams - USB microphone" },
      { band: "volume", icon: "volumeMedium", title: "45%", subtitle: "Volume - Headphones" },
      { band: "bluetooth", icon: "bluetooth", title: "1", subtitle: "Bluetooth - 1 device connected" },
      { band: "power", icon: "battery", title: "83%", subtitle: "Battery - On battery - Balanced" },
    ],
  },
];
