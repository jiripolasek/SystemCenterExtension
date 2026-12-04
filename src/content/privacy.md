# Privacy Policy

*Last updated December 3, 2026*

This policy covers **System Center for Command Palette**, a Windows extension for Microsoft PowerToys published by Ji&#345;&#237; Pol&#225;&#353;ek, and this website.

## What the extension accesses

System Center reads information from Windows to show the status of your PC and run the commands you choose. This includes audio devices and app sessions, displays and power status, network adapters and addresses, Wi-Fi and Bluetooth devices, and Windows users and notification area icons. The microphone activity command reads the names of apps with active audio sessions. It does not record audio.

Windows may ask for location permission before it lets the extension list nearby Wi-Fi networks. If you enter a Wi-Fi password to join a network, System Center passes it to Windows. Windows manages the network profile and handles VPN sign-in.

## What stays on your PC

Your public IP lookup preferences and tray icon placement are stored under your Windows user account. System Center also caches tray icon images locally. Copy commands put the value you select on the Windows clipboard, where your Windows clipboard history and sync settings apply. Recoverable errors can write the operation name, error type, and error code to the Command Palette host log.

You can use the extension without an account. System Center includes no advertising or usage analytics.

## Optional public IP lookups

System Center gets your **local IP address** from Windows. Looking up your **public IP address** requires an external service. Before the first lookup, the extension asks for permission and lets you choose **ipify** or **Cloudflare (icanhazip)**. Each lookup sends an HTTPS request to that provider, which sees your public IP address. The most recent result is held in memory for the Dock.

Lookups run on demand by default. If you enable **automatic refresh**, System Center contacts your chosen provider at startup and every 15 minutes while the extension is running, even when the Public IP band is unpinned. Open **Public IP lookup settings** from the copy command's context menu to change providers, turn off automatic refresh, or choose **Disable public IP lookup**.

The separate speed test command opens Cloudflare's speed test in your browser when you select it. For details about the external services, see [ipify](https://www.ipify.org/) and the [Cloudflare Privacy Policy](https://www.cloudflare.com/privacypolicy/).

## Your controls

Use **Manage tray icons** in System Center to change which icons appear on the Dock. Use Windows Settings to forget Wi-Fi profiles, review microphone and location permissions, clear clipboard history, or uninstall the extension.

Windows, PowerToys, and the Microsoft Store have their own diagnostic and privacy settings. See the [Microsoft Privacy Statement](https://www.microsoft.com/en-us/privacy/privacystatement).

## This website

Choosing a light or dark theme saves that preference in your browser. Clear this site's browser data to remove it. The site serves its fonts and images locally and uses no analytics scripts.

GitHub Pages hosts the website. GitHub logs visitors' IP addresses for security. See [GitHub Pages data collection](https://docs.github.com/en/pages/getting-started-with-github-pages/what-is-github-pages#data-collection) and the [GitHub General Privacy Statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

## Changes and contact

Updates to this policy appear here with a revised date. For a privacy question, email [support@jiripolasek.com](mailto:support@jiripolasek.com). The publisher uses your email address and message to respond.
