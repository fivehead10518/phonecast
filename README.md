# Phonecast 2.0

Brings your Android phone to your Windows PC – over Wi-Fi or USB. Every app on your phone gets its own entry in the
Windows Start menu and opens in its own window on the PC, like a Windows program, while the phone stays locked in
your pocket. A second window shows the whole screen of your phone or tablet. You use everything with the mouse and
keyboard of the PC, and Phonecast finds the device by itself, even after a new IP address.

<p align="center">
  <img src="docs/how-it-works.svg" width="800" alt="A Windows PC next to an Android phone, connected over Wi-Fi: the same three apps from the phone open in three windows of different sizes on the PC, each with its own taskbar button.">
</p>

## Download

[![Latest release](https://img.shields.io/github/v/release/fivehead10518/phonecast?label=latest%20release)](https://github.com/fivehead10518/phonecast/releases/latest)

**[Download the latest version](https://github.com/fivehead10518/phonecast/releases/latest)**
(`Phonecast-<version>.zip` under *Assets*), unzip it and run `Setup.exe`. Older versions: see the
[Release history](#release-history) and the [Releases page](https://github.com/fivehead10518/phonecast/releases).

## Requirements

- Windows 10 or 11
- Android device with Android 11 or later (for *Wireless debugging*) – or Android 10 and older with a USB cable
- PC and device on the same Wi-Fi network, or the PC on the hotspot of the phone (needs *USB debugging* turned on as well)

## First start (one time only)

1. On the device, turn on the developer options: *Settings → About phone* (or *About tablet*) → tap
   *Build number* 7 times.
2. *Settings → System → Developer options* → turn on **Wireless debugging**.
3. Start *Phonecast* from the Start menu. If it does not find a device, click **Pair device …**.
4. On the device, tap *Wireless debugging → Pair device with pairing code*, enter the 6-digit code in Phonecast and
   click **Pair** (Phonecast fills in the address by itself).

Alternatively via USB cable: turn on *USB debugging*, plug in the cable, allow the prompt on the device and start
Phonecast – after that you can unplug the cable. Devices already paired with this PC (for example by
[Mouse Bridge for Android](https://github.com/fivehead10518/mouse-bridge-for-android)) are found without pairing.

## Your phone's apps on the PC

- After installing, the apps of your phone appear under *All apps* in the Start menu, in the *Phone* category,
  with their real icons (a small phone badge marks them). Pin them to Start or the taskbar like any other app.
- Each app opens in its own window. The window is only as large as the app's picture (no black bars) and opens
  again at the place where you last closed it. Apps made for portrait only stay narrower than a tablet,
  because beyond that some of them draw black bars themselves.
- The apps you are using on the phone show up in the taskbar by themselves, like Handoff on Apple devices: the ones used
  last and still open there. One click opens the app on the PC, on the same page – if it is on the phone's screen right now,
  it moves over and the phone goes to its home screen. There are never more than three, counting open app windows; system
  apps such as *Settings* and protected or already pinned apps are left out; and after three minutes without touching the
  phone they disappear. A suggestion you click or close stays away until you use the app on the phone again, and no older
  app takes its place; right-click a button to pin the app for good. Music apps, tools such as the calculator, and apps that need the phone's camera or microphone are off at first; Phonecast recognizes them by what they declare to Android, not by a list of names. Turn any app on or off in the notification-area menu under *Open suggestions with*. To turn all
  this off, untick *Suggest apps on this PC* in the menu of the notification-area icon.
- You decide what a suggestion opens. Click the notification-area icon: *Open suggestions with* lists the apps you used last on the
  phone. For each one, *Other app or website…* shows all apps installed on the PC, including web apps (PWAs) installed in Chrome;
  or type a web address there. This also works for protected apps such as banking, which cannot be shown on the PC.
  You can also switch an app back to its window or untick *Suggest*. Until you choose something, a suggestion opens the
  page that is open on the phone in the browser if the app names it, otherwise the app from the phone in a window.
  Browsers and search apps are only suggested while there is such a page; incognito tabs stay on the phone.
  Videos pause on the phone, and YouTube continues at the same position. The app stays open on the phone.
  After you open or close an app on the PC, it is not suggested again until you use it on the phone: at once if you open it, or
  another page in it, there again; after two minutes if it is still in the foreground there. No older app takes its place. Programs and web apps are not suggested while
  they are already open on the PC. Nothing is installed on the phone for this, and the addresses are kept in memory only.
  Your choices are plain text in `%LOCALAPPDATA%\Phonecast`: `oeffnen-mit.txt` (package name, choice, `an`/`aus` for on/off, Windows app ID) and
  `webseiten.txt` (package name, https address and, to have a Chrome web app open the exact page too, the 32 letters
  after `--app-id=` in its shortcut). Changes to these files apply without a restart.
  The apps in the Start menu always open the app from the phone.
- The phone stays locked and its screen can stay off. You can keep using the phone at the same time: its on-screen
  keyboard works as usual, while you type on the PC with the PC keyboard.
- Open the same app on the phone and its window on the PC blurs and waits. Once you leave the app on the phone, it
  picks up on the PC where you left off. The phone always comes first: an app that is on its screen
  is not taken away when you open it from the Start menu or a pinned icon; it opens there once you leave it on the phone.
  Only a click on one of the suggestions in the taskbar fetches it right away.
- Apps protected with fingerprint, face or PIN, and content an app marks as secure, are not shown on the PC; the
  window asks you to unlock on the phone instead.
- A phone icon in the notification area shows whether the phone is connected (grey and crossed out: not connected).
  Its menu can play the phone's sound on the PC.
- While the phone is connected, its notice *Wireless debugging connected* stays hidden.
- Phone not connected? The app window opens anyway and shows *Phone not connected* with **Try again**. As soon as the
  phone is back on the Wi-Fi, the app starts in the same window by itself – also after a short drop during use.
- To switch to another phone, choose *Pair new device…* in the menu of the notification-area icon.
- This part of Phonecast starts with Windows; to stop it, choose *Quit* in the menu of the notification-area icon.

## The whole screen in one window

- Clicking *Phonecast* in the Start menu or taskbar shows the whole screen of the device. The window opens in the
  right third of the screen at a fixed size, upright and in the device's aspect ratio (no black bars). It does not
  turn with the device: if you rotate the phone, the picture turns inside the window.
- The icon at the top left of the window does nothing when clicked, so a double-click there cannot close the window.
- From the second start on, a placeholder window (Windows Mica style) appears right away at the exact place and
  size of the coming window; the picture replaces it as soon as it is ready. Closing it cancels the start.
- Clicking the icon again brings the window to the front.
- The PC keyboard acts like a real keyboard on the device; the on-screen keyboard stays hidden while the window is
  open, and the notice *Wireless debugging connected* is hidden too.

## Security and privacy

- *Wireless debugging* and *USB debugging* give connected PCs far-reaching access to the device. Pair only with
  your own PC; if you no longer use Phonecast, turn off debugging and the developer options again.
- The connection over the network is always encrypted: either Android's *Wireless debugging* (TLS) or Phonecast's own tunnel
  (TLS 1.2, both sides check each other's certificate). For the tunnel, Phonecast starts a small helper on the device – no app is
  installed – and opens adb's port 5555 there. That port stays open until the device restarts and only lets in PCs you
  have allowed; Phonecast itself never sends anything to it over the network. The keys are in `%LOCALAPPDATA%\AdbTunnel`.
- No data is sent to the internet – everything runs locally between the PC and the device. To find the device
  again, Phonecast only checks your own local network.
- Stored: the selected device (serial number, last addresses, model name, window position) in
  `%APPDATA%\Phonecast\device.json` – delete this file to use a different device – and a short start log
  (`startup.log`, kept under 64 KB) in the same folder.
- For the app windows: the list of apps, their icons, window positions and a short log in `%LOCALAPPDATA%\Phonecast`;
  the Start menu entries in your user's Start menu folder. Uninstalling removes the entries.

## Troubleshooting

- Device not found: is *Wireless debugging* still on? (Android sometimes turns it off after a Wi-Fi change.) Are the
  PC and the device on the same network?
- Not found on the phone's hotspot: after the phone restarts, Phonecast has to connect once over the usual Wi-Fi or USB; it
  then prepares the hotspot connection by itself. *USB debugging* must be on.
- Letters such as Z/Y or umlauts come out wrong: choose your layout once on the device under
  *Settings → System → Keyboard → Physical keyboard*.

## Release history

Full notes and downloads: [Releases page](https://github.com/fivehead10518/phonecast/releases).

| Version | Date | Highlights |
|---|---|---|
| [2.3.1](https://github.com/fivehead10518/phonecast/releases/tag/v2.3.1) | 2026-12-24 | An app you closed on the PC is only suggested again when it is in the foreground on the phone, not just because it is still open there |
| [2.3.0](https://github.com/fivehead10518/phonecast/releases/tag/v2.3.0) | 2026-12-24 | Choose for each app what its suggestion in the taskbar opens: a Windows app, a web app (PWA), a website or the phone app – in the notification-area menu under *Open suggestions with*, with a searchable list of your apps. Nothing is assigned at first; the assignments and exclusions built into earlier versions are gone, and each app has its own switch. New menu entry *Pair new device…*. Apps uninstalled, installed or updated on the phone are noticed within a minute. The app stays open on the phone |
| [2.2.1](https://github.com/fivehead10518/phonecast/releases/tag/v2.2.1) | 2026-12-24 | Portrait-only apps such as JOHN REED no longer show black bars: their window stays below the width from which they draw them; Win+arrow keys snap app windows, and narrow ones snap to the right edge; the notice shown while the phone sends no picture yet matches the others |
| [2.2.0](https://github.com/fivehead10518/phonecast/releases/tag/v2.2.0) | 2026-12-24 | The apps you are using on the phone appear in the taskbar by themselves; one click continues them on the PC – web pages, YouTube videos and apps with a good website in the browser |
| [2.1.0](https://github.com/fivehead10518/phonecast/releases/tag/v2.1.0) | 2026-12-24 | Also works over the phone's hotspot; every network connection is encrypted (port 5555 is no longer used over the network) |
| [2.0.8](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.8) | 2026-12-23 | The notification-area icon switches within about 2 seconds when the phone leaves the Wi-Fi (up to a minute before), and Phonecast reconnects within seconds when it is back; while not connected, the phone in the icon is grey as well as crossed out |
| [2.0.7](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.7) | 2026-12-23 | New notification-area icon in the style of the Windows icons: a phone outline, crossed out while the phone is not connected; drawn to match the display scale |
| [2.0.6](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.6) | 2026-12-23 | The notice "Wireless debugging connected" on the phone now stays hidden whenever Phonecast is connected, not only while the whole-screen window is open |
| [2.0.5](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.5) | 2026-12-22 | The notification-area menu is now a native Windows menu: standard font size and spacing, light or dark like the taskbar |
| [2.0.4](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.4) | 2026-12-22 | The PC window now also blurs and waits when you open the app on the phone from a notification or shortcut |
| [2.0.3](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.3) | 2026-12-22 | The phone comes first: open an app on the phone and its PC window blurs and waits, then continues where you left off; an app in use on the phone is no longer taken away when you open it on the PC |
| [2.0.2](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.2) | 2026-12-22 | Reconnects within seconds after Wi-Fi drops, and "Try again" always starts a new search; app windows respect each app's size limits and resize smoothly without black bars; native Windows notifications; the notification-area icon follows light and dark mode |
| [2.0.1](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.1) | 2026-12-21 | New name: **Phonecast** (program, folders, Start menu); settings, paired phone and window places are kept |
| [2.0.0](https://github.com/fivehead10518/phonecast/releases/tag/v2.0.0) | 2026-12-21 | Every phone app in the Start menu, each in its own window |
| [1.0.8](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.8) | 2026-12-10 | Looking for your phone no longer briefly connects to other Android devices on the network (such as a tablet used by another program) |
| [1.0.7](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.7) | 2026-12-09 | Fixed window size, no longer changes when the device is rotated; no window menu or double-click close on the title-bar icon |
| [1.0.6](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.6) | 2026-12-09 | Window appears right away (placeholder in Mica style); faster connection; adb 37.0.3 |
| [1.0.5](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.5) | 2026-12-09 | scrcpy 5.0.1 with hardware decoding (about 5× less CPU load); native ARM64 on Windows on ARM; window opens in the device's orientation |
| [1.0.4](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.4) | 2026-12-08 | The notice "Wireless debugging connected" is hidden while the window is open |
| [1.0.3](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.3) | 2026-12-08 | No on-screen keyboard on the device while you type on the PC |
| [1.0.2](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.2) | 2026-11-28 | Pair without a cable (pairing code); finds a new *Wireless debugging* port by itself |
| [1.0.1](https://github.com/fivehead10518/phonecast/releases/tag/v1.0.1) | 2026-11-28 | First release |

## Uninstall

*Settings → Apps → Installed apps → Phonecast → Uninstall*. This also removes the Start menu entries of your
phone's apps. If you want, the settings are removed as well.

## Technology and licenses

Phonecast uses [scrcpy](https://github.com/Genymobile/scrcpy) and the Android Debug Bridge (adb). Phonecast is
licensed under the MIT License (`LICENSE`); licenses of the included components in `third_party/`:
`THIRD-PARTY-NOTICES.txt`. "Android" is a trademark of Google LLC; this program is not affiliated with Google or
Microsoft.
