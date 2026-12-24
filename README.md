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

## Install

1. Download `Phonecast-<version>.zip` from the [latest release](https://github.com/fivehead10518/phonecast/releases/latest).
2. Unzip it and run `Setup.exe`.

## Requirements

- Windows 10 or 11
- Android 11 or later (older versions: USB only)
- PC and phone on the same Wi-Fi, or the PC on the phone's hotspot

## Connect your phone

1. *Settings → About phone*: tap *Build number* 7 times.
2. *Settings → System → Developer options*: turn on **Wireless debugging**.
3. Start *Phonecast* on the PC and click **Pair device …**.
4. On the phone, tap *Wireless debugging → Pair device with pairing code* and enter the code on the PC.

## Continue on your PC

<p align="center">
  <img src="docs/continue-on-pc.svg" width="800" alt="A map with a route is open on an Android phone. The Windows taskbar suggests this app and two others, each with a small phone badge; one click opens the map on the PC with the same route.">
</p>

- **Pick up where you left off:** the apps you are using on your phone appear in the Windows taskbar. Click one to continue.
- **Open it your way:** as a Windows app, web app, website or the app from your phone.
- **Only the apps you want:** turn suggestions on or off for each app.
- **No clutter:** you see three apps at most, and they disappear when you stop using your phone.

To choose, click the phone icon next to the Windows clock and open *Open suggestions with*.

<details>
<summary>Advanced: open the exact page in a web app</summary>

A web app you pick in the menu opens on its start page. To continue on the page from your phone, add a line to `%LOCALAPPDATA%\Phonecast\webseiten.txt`:

`<Android package name> <https address> <Chrome app ID>`

The app ID is the 32 letters after `--app-id=` in the web app's shortcut.

</details>

## Privacy and security

- Everything stays between PC and phone
- Network connections are encrypted
- No app is installed on the phone

**Disclaimer:** Debugging gives a paired PC far-reaching access: pair only your own PC, and turn debugging off when you stop using Phonecast.

## More

- [What's new and older versions](https://github.com/fivehead10518/phonecast/releases)
- Built on [scrcpy](https://github.com/Genymobile/scrcpy) and adb. [MIT License](LICENSE), [third-party licenses](THIRD-PARTY-NOTICES.txt).
- "Android" is a trademark of Google LLC. Not affiliated with Google or Microsoft.
