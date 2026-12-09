# Screen Mirror for Android 1.0.5

Shows the screen of your Android phone or tablet in a window on your Windows PC – over Wi-Fi or USB. You can
use the device with the mouse and keyboard of the PC. One click on the icon in the taskbar is enough: the app
finds the device by itself, even after a new IP address.

<p align="center">
  <img src="docs/how-it-works.svg" width="860" alt="A Windows PC with a window showing the screen of an Android phone next to it: the picture goes to the PC over Wi-Fi, mouse and keyboard input goes to the phone.">
</p>

## Download

[![Latest release](https://img.shields.io/github/v/release/fivehead10518/screen-mirror-for-android?label=latest%20release)](https://github.com/fivehead10518/screen-mirror-for-android/releases/latest)

**[Download the latest version](https://github.com/fivehead10518/screen-mirror-for-android/releases/latest)** –
under *Assets*, click `AndroidScreenMirror-<version>.zip`. One package for all Windows PCs (x64 and ARM64).
What changed in each version: see [Release history](#release-history) and the
[Releases page](https://github.com/fivehead10518/screen-mirror-for-android/releases).

## Requirements

- Windows 10 or 11 (64-bit; on Windows on ARM such as Snapdragon X, the native ARM64 build of scrcpy is installed)
- Android device on the same Wi-Fi network as the PC, with *Wireless debugging* (Android 11 or later, no cable
  needed) – or with *USB debugging* and a USB cable for the first start
- No administrator rights needed, no app on the Android device

Language: chosen automatically from the Windows display language – German if Windows is set to German,
otherwise English. This applies to the app and the installer; there is nothing to set.

## Installation

1. Download `AndroidScreenMirror-<version>.zip` from the
   [latest release](https://github.com/fivehead10518/screen-mirror-for-android/releases/latest) and unzip it.
2. Double-click `Setup.exe`. Windows may ask for confirmation ("Windows protected your PC" → *More info* →
   *Run anyway*) because the program is not signed.
3. Choose whether you want a desktop shortcut and click **Install**.

It is installed to `%LOCALAPPDATA%\Programs\AndroidScreenMirror`, with an entry under *All apps* in the Start
menu and under *Settings → Apps* (for uninstalling). To pin it to the taskbar: right-click the entry in the
Start menu → *Pin to taskbar*.

## First start (one time only)

No cable needed (Android 11 or later):

1. On the Android device, turn on **developer options**: *Settings → About phone* (or *About tablet*)
   *→ tap "Build number" 7 times*.
2. *Settings → System → Developer options →* turn on **Wireless debugging**.
3. Start the app (it is listed as *Android Screen Mirror* in the Start menu). If it does not find a device, click
   **Pair device …**.
4. On the device, tap *Wireless debugging → Pair device with pairing code*. Enter the 6-digit code in the app and
   click **Pair** (the app fills in the address by itself; if not, type the address shown on the device).

Alternatively with a USB cable (also for Android 10 and older): turn on **USB debugging** instead, connect the
device, allow the prompt on the device and start the app. It switches the device to Wi-Fi mode – after that you
can unplug the cable.

If several Android devices can be reached, the app asks once which one to use and remembers your choice.
Devices that are already paired with this PC (for example by
[Mouse Bridge for Android](https://github.com/fivehead10518/mouse-bridge-for-android)) are found without pairing
again.

## Usage

- The window opens centred in the right third of the main screen, at a fixed size with exactly the aspect
  ratio of the device (no black bars). Its title is the name of the device.
- The title bar follows the light/dark mode of Windows.
- Clicking the app icon again while the window is open brings the window to the front.
- Typing: the keyboard of the PC acts like a real keyboard connected to the device, so the on-screen keyboard
  of the device stays hidden while the window is open (also when you type on the device itself). The app turns
  off the Android setting *Show on-screen keyboard while physical keyboard is active* for that time and turns
  it back to your value when the window is closed. If letters such as Z/Y or umlauts come out wrong, choose
  your layout once on the device: *Settings → System → Keyboard → Physical keyboard*.
- The system notice *Wireless debugging connected* is hidden from the device's notification shade. Android
  does not allow turning it off, so the app snoozes it for 4 hours and renews that every minute while the window
  is open.
- New IP address of the device: found automatically. With *Wireless debugging*, Android picks a new port each time
  it is turned on again – the app finds it by itself. If the device is not found, check that *Wireless debugging*
  is still on (Android may turn it off after a change of Wi-Fi network).
- Connected by USB cable only (USB debugging): after restarting the device, Android turns off the Wi-Fi mode –
  connect the cable once and start the app again.

## Security and privacy

- "USB debugging" and "Wireless debugging" give connected PCs far-reaching access to the Android device. Only
  pair it with your own PC; if you no longer use the app, turn off debugging and the developer options again.
- To find the device after an IP change, the app checks the devices of your own local network (/24) for the
  adb port 5555; to find a new *Wireless debugging* port, it checks the ports 30000–50000 of the last known
  address of the device only. Nothing is sent to the internet. Everything runs locally between the PC and the
  device.
- Only this is stored: the serial number, the last IP address and the last *Wireless debugging* address of the
  selected device in `%APPDATA%\AndroidScreenMirror\device.json`. Delete this file to use a different device.
  While the window is open, `ime-restore.json` in the same folder holds the original value of the on-screen
  keyboard setting, so it can be restored even after a crash.

## Release history

Full notes and downloads: [Releases page](https://github.com/fivehead10518/screen-mirror-for-android/releases).

| Version | Date | Highlights |
|---|---|---|
| [1.0.5](https://github.com/fivehead10518/screen-mirror-for-android/releases/tag/v1.0.5) | 2026-12-09 | scrcpy 5.0.1 with hardware decoding (about 5× less CPU load); native ARM64 on Windows on ARM; window opens in the device's orientation |
| [1.0.4](https://github.com/fivehead10518/screen-mirror-for-android/releases/tag/v1.0.4) | 2026-12-08 | The notice "Wireless debugging connected" is hidden while the window is open |
| [1.0.3](https://github.com/fivehead10518/screen-mirror-for-android/releases/tag/v1.0.3) | 2026-12-08 | No on-screen keyboard on the device while you type on the PC |
| [1.0.2](https://github.com/fivehead10518/screen-mirror-for-android/releases/tag/v1.0.2) | 2026-11-28 | Pair without a cable (pairing code); finds a new *Wireless debugging* port by itself |
| [1.0.1](https://github.com/fivehead10518/screen-mirror-for-android/releases/tag/v1.0.1) | 2026-11-28 | First release |

## Uninstall

*Settings → Apps → Installed apps → Android Screen Mirror → Uninstall*. If you want, the settings are removed
as well.

## Technology and licenses

The app uses [scrcpy](https://github.com/Genymobile/scrcpy) and the Android Debug Bridge (adb). The installer
and all dialogs use the Windows task dialog.

Screen Mirror for Android is licensed under the MIT License (`LICENSE`). Licenses of the included components
in `third_party/`: see `THIRD-PARTY-NOTICES.txt`. "Android" is a trademark of Google LLC; this program is not
affiliated with Google or Microsoft.
