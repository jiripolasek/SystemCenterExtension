// Rows in the 2x sprite, rendered from the extension's dark artwork and Segoe Fluent Icons.
const names = [
  "accessibility", "airplane", "battery", "batteryCharging", "batteryKeyboard", "bluetooth",
  "bluetoothOn", "cast", "checked", "computer", "connect", "copy",
  "desktop", "desktopIcons", "disconnect", "displayOff", "displaySettings", "duplicate",
  "energySaver", "extend", "globe", "headphones", "headphonesCurrent", "headphonesOutput",
  "hdrOff", "home", "inputLanguage", "keyboard", "localIp", "lock",
  "mic", "micCurrent", "micOff", "mixer", "mouse", "notifications",
  "pcOnly", "power", "powerBalanced", "powerBalancedCurrent", "powerEfficiency", "powerPerformance",
  "present", "project", "refresh", "second", "settings", "speaker",
  "speakerCurrent", "speed", "system", "systemMenu", "task", "tray",
  "unchecked", "volumeDown", "volumeHigh", "volumeMedium", "vpn", "wifi",
  "wifiConnected", "wifiMedium", "wifiOn", "wifiWeak",
  "taskManager", "sleep", "hibernate", "restart", "users", "signOut",
  "drive", "documents", "pictures", "delete", "launcher",
  "everything", "powerToys", "screenToGif", "eng", "engActive", "ces", "cesActive", "iconMenu", "keyboardSettings",
] as const;

export type PaletteIcon = (typeof names)[number];

export function paletteIconRow(icon: PaletteIcon) {
  return names.indexOf(icon);
}
