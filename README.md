# Phonecast

Use your Android phone's apps on your Windows PC, each in its own window, over Wi-Fi or USB.

<p align="center">
  <img src="docs/how-it-works.svg" width="800" alt="A Windows PC next to an Android phone, connected over Wi-Fi: the same three apps from the phone open in three windows of different sizes on the PC, each with its own taskbar button.">
</p>

[![Latest release](https://img.shields.io/github/v/release/fivehead10518/phonecast?label=latest%20release)](https://github.com/fivehead10518/phonecast/releases/latest)

## Features

- **Apps in the Start menu:** open and pin them like Windows programs.
- **Phone stays free:** it can stay locked, or you can use another app on it.
- **Handoff:** apps you are using on the phone appear in the taskbar; one click continues them on the PC.
- **Whole screen:** *Phonecast* in the Start menu shows the entire phone or tablet.
- **Sound:** play the phone's sound on the PC.
- **Reconnects by itself**, even with a new IP address.

## Install

1. Download `Phonecast-<version>.zip` from the [latest release](https://github.com/fivehead10518/phonecast/releases/latest).
2. Unzip it and run `Setup.exe`.

You need:

- Windows 10 or 11
- Android 11 or later (older versions: USB only)
- PC and phone on the same Wi-Fi, or the PC on the phone's hotspot

## Connect your phone

1. *Settings → About phone*: tap *Build number* 7 times.
2. *Settings → System → Developer options*: turn on **Wireless debugging**.
3. Start *Phonecast* on the PC and click **Pair device …**.
4. On the phone, tap *Wireless debugging → Pair device with pairing code* and enter the code on the PC.

- **With a cable:** turn on *USB debugging*, plug in the phone, allow the prompt and start Phonecast.
- **For the hotspot:** also turn on *USB debugging* and connect once over Wi-Fi or USB after each phone restart.

## Good to know

- **The phone comes first:** open an app there and its PC window waits until you leave it.
- **Protected content** (banking, fingerprint, PIN) is not shown on the PC.
- **Everything else is in the menu** of the phone icon in the notification area: sound, pairing a new device, suggestions, quit.

## Taskbar suggestions

- Up to three apps, hidden after three minutes without touching the phone.
- An app you close on the PC comes back only when you use it on the phone again.
- *Open suggestions with* sets for each app whether it is suggested and what it opens: a Windows app, a web app, a website or the phone app.
- Music, camera, phone and tool apps are off at first.

<details>
<summary>Edit the choices as text files</summary>

In `%LOCALAPPDATA%\Phonecast`, applied without a restart:

- `oeffnen-mit.txt`: package name, choice (`automatisch`, `programm`, `pwa`, `website`, `handy`), `an` or `aus` (on/off), Windows app ID
- `webseiten.txt`: package name, https address, Chrome app ID (the 32 letters after `--app-id=` in the web app's shortcut; opens the exact page in the web app)

</details>

## Privacy and security

- Everything stays between PC and phone; nothing is sent to the internet.
- Network connections are encrypted. No app is installed on the phone.
- Debugging gives a paired PC far-reaching access: pair only your own PC, and turn debugging off when you stop using Phonecast.
- For its encrypted tunnel, Phonecast opens adb port 5555 on the phone until it restarts. Only PCs you have allowed can use it.
- Settings and logs are in `%APPDATA%\Phonecast` and `%LOCALAPPDATA%\Phonecast`, keys in `%LOCALAPPDATA%\AdbTunnel`.

## Troubleshooting

- **Phone not found:** check that *Wireless debugging* is still on; Android sometimes turns it off when the Wi-Fi changes.
- **Wrong letters (Z/Y, umlauts):** choose your layout on the phone under *Settings → System → Keyboard → Physical keyboard*.
- **Uninstall:** *Windows Settings → Apps → Installed apps → Phonecast*.

## More

- [Release notes and older versions](https://github.com/fivehead10518/phonecast/releases)
- Built on [scrcpy](https://github.com/Genymobile/scrcpy) and adb. [MIT License](LICENSE), [third-party licenses](THIRD-PARTY-NOTICES.txt).
- "Android" is a trademark of Google LLC. Not affiliated with Google or Microsoft.
