# Magic Trackpad 2 for Windows, with a Mac-like control panel

Based on [vitoplantamura/MagicTrackpad2ForWindows](https://github.com/vitoplantamura/MagicTrackpad2ForWindows): the Microsoft-signed driver for the Apple Magic Trackpad 2, with a **completely redesigned control panel** and a **one-click installer**. You manage the trackpad the way you would on a Mac: similar pages, animated previews of every gesture, and a pop-up when you switch the trackpad on, just like Surface accessories.

The driver itself is unchanged (release v2.3). All work in this project is in the control panel (`AmtPtpControlPanel.WinUI3`) and the installer.

![Overview](assets/screenshots/overview.png)

## Install

Download `MagicTrackpad2-Setup-<version>-x64.exe` from [Releases](../../releases) and run it. The installer:

- installs the driver (v2.3, signed by Microsoft) and the control panel in one go;
- adds a Start menu shortcut, optionally a desktop shortcut, and can start the app with Windows;
- shows up in *Settings > Apps > Installed apps* for uninstalling, and asks whether to remove the driver too.

Requires Windows 11 x64; the Windows touchpad settings in the app require 24H2 or later. The installer is not code-signed (yet): SmartScreen shows *Unknown publisher*, choose *More info > Run anyway*. You can verify the file against the SHA-256 in the `.sha256` file of the release.

Remove other trackpad drivers or tools first (imbushuo, the 2021 Apple driver, Magic Utilities, Trackpad++).

**Silent install**, for example as a Win32 app in Intune:

```powershell
MagicTrackpad2-Setup-1.0.1-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS="autostart"
```

| | |
|---|---|
| Uninstall | `"C:\Program Files\Magic Trackpad 2 Control Panel\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES` (keeps the driver) |
| Detection rule | File `C:\Program Files\Magic Trackpad 2 Control Panel\AmtPtpControlPanel.WinUI3.exe`, version 1.0.1.0 or higher |

*Start with Windows* is a per-user setting. When installing as SYSTEM it does not reach the user; they can turn it on in the app.

## What the control panel does

### Laid out like the macOS trackpad settings

| Page | Contents |
|---|---|
| **Overview** | Status (USB or Bluetooth, driver active), battery level, quick settings as tiles, shortcuts |
| **Point & click** | Pointer speed, Force Touch button behaviour, click pressure, silent clicking, tap to click, secondary click, double-tap to drag, precision options |
| **Scroll & zoom** | Natural scrolling, two-finger scrolling, pinch to zoom |
| **More gestures** | The Windows three- and four-finger gestures, with their Mac counterpart (Task View is Mission Control, Search is Spotlight) |
| **Live view** | What the trackpad registers right now: fingers, pressure, palm |
| **General** | Start with Windows, language, theme, sensitivity after typing, advanced driver options |

Every page has a drawn trackpad that performs the gesture. Hover over a setting (or Tab to it) and it shows exactly that gesture.

![Point & click](assets/screenshots/point-and-click.png)

![Scroll & zoom](assets/screenshots/scroll-and-zoom.png)

### Two kinds of settings, clearly separated

- **Windows touchpad settings** (speed, tapping, scrolling, zooming, sensitivity) apply **instantly and without administrator rights**. They use the official Windows API (`SPI_GETTOUCHPADPARAMETERS` / `SPI_SETTOUCHPADPARAMETERS`, Windows 11 24H2 and later). Change them in Windows Settings and the app picks it up immediately. They apply to every touchpad on the PC, including a laptop's own; the app says so.
- **Driver settings** (click behaviour, click pressure, silent clicking, precision) carry a **shield**. Change one and a bar with *Revert* and *Apply* appears at the bottom. Apply asks Windows for permission (UAC) and writes the setting for both the USB and the Bluetooth driver.

![Apply bar](assets/screenshots/apply-bar.png)

The app itself runs without administrator rights. Only saving driver settings goes through a separate elevated helper process.

### Find and pair the trackpad, like Swift Pair

The Magic Trackpad does not support Swift Pair, so the app searches itself. As long as no Magic Trackpad is paired, it looks for unpaired Bluetooth devices in the background (15 seconds searching, 15 seconds pause, as searching keeps the Bluetooth radio busy). Switch the trackpad on and a card appears in the bottom-right corner:

![Found](assets/screenshots/card-found.png)

*Pair* pairs right away, without a code. If the trackpad asks to compare a code, or pairing fails, the Windows *Add a device* dialog opens. Once paired and connected, the connected card follows. Click it to open the control panel.

![Connected](assets/screenshots/card-connected.png)

### Notification area

- Its own icon: a silver Magic Trackpad, drawn separately per size so it is sharp at 16 px too.
- Tooltip and menu show status and battery level, for example *Connected via Bluetooth - 80%*.
- Quick toggles in the menu: *Tap to click* and *Natural scrolling*.
- A notification when the battery drops below 20% (once per discharge).
- Minimise and close hide the window to the notification area; *Exit* is in the menu.
- *Start with Windows* starts the app hidden in the notification area.
- Only one instance runs; starting it again brings the existing window to the front.

### Also

- English and Dutch, light and dark theme (or follow Windows), Mica background like Windows 11.
- The status follows connecting and disconnecting within seconds.
- Screen readers get the name and description of every setting.

## Changes compared to the original

1. **Two patches** on the original control panel (commits `f512f11` and `75201a6`): it runs without administrator rights and speaks Dutch, and it targets .NET 10 instead of .NET 8, which is out of support.
2. **The control panel rebuilt**:

| Commit | What |
|---|---|
| `07f8d4a` | macOS-style redesign, Windows touchpad settings, gesture animations, Apply bar, notification area with status and toggles, theme |
| `d2a22dd`, `e900db9` | Silver trackpad icon for notification area, window, taskbar and exe |
| `7c21514` | Card the first time the trackpad connects |
| `175ac51` | Find and pair a new trackpad from a card |
| `7504167` | Fix: a switched-off trackpad still counted as connected |
| `ff55a54` | Notice a switched-off trackpad within seconds instead of a minute |
| `3bd29f1` | Driver release, install log and patches in `install/` |
| `08e19e8` | Fix: over USB the driver showed as not active |
| `8605c1e` | Installer |

## Tested

On 2026-12-09 with a real Magic Trackpad 2 (USB-C model, PID 0324) over Bluetooth and USB, on Windows 11 25H2:

| Test | Result |
|---|---|
| Switch on a new trackpad | Found as *Magic Trackpad*, card appeared |
| Pair from the card | Paired and connected; driver `AmtPtpHidFilter` active on the trackpad |
| Status and battery | Connected via Bluetooth, 80% |
| Apply, UAC approved | Saved for both drivers, kept after restart |
| Apply, UAC declined | Nothing changed, no error, bar stays |
| Trackpad off and on again | Status follows within seconds |
| Windows settings from the app | Applied instantly, original values restored exactly after the test |
| Plug in the USB cable | Bluetooth lets go, USB driver `AmtPtpDeviceUsbUm` active, trackpad works |
| Battery over USB | 84%, after turning on *Driver access without administrator rights* and re-plugging the cable |
| Unplug and replug the cable | Status and battery back within 3 seconds |
| Three- and four-finger gestures | Work |
| Installer | Installs driver and app, app runs without administrator rights afterwards |

**Not tested yet:** the quick toggles in the notification area menu. Over USB one part of the trackpad (`MI_00`, *USB Input Device*) reports error code 10; the trackpad itself (`MI_01`) works fine.

### Things worth knowing

- **Connecting can take a minute.** After being off for a few minutes, the trackpad can take 30 to 70 seconds to connect over Bluetooth. **Click it once after switching it on** and it connects within a few seconds. Turning off *Allow the computer to turn off this device to save power* for the Bluetooth adapter (Device Manager) also helped in our tests.
- **A switched-off trackpad stays "present" for a while.** Windows keeps the Bluetooth devices of a paired trackpad and only removes the HID device once the connection is officially dropped: measured **51 seconds** after switching off. The Bluetooth link itself reports it within seconds, so the app watches both.
- **USB settings empty the first time over USB.** When the trackpad was first connected over USB, the USB driver settings were empty, so over USB it ran with the defaults (silent clicking off). The app notices the difference and asks you to *Apply*, which writes the settings to both drivers.
- **Battery over USB needs driver access.** The USB driver reports the battery level through a named pipe that only administrators may open by default. With *Driver access without administrator rights* (General) turned on, the app can read it; the driver picks up that setting after re-plugging. Without it, the app shows *Driver active* with an explanation.
- **Battery over Bluetooth without administrator rights.** The Bluetooth driver only gives the battery level to administrators. The app then uses the level Windows itself keeps. Order: Bluetooth driver, USB driver, Windows.

## Build

**Driver:** see [`install/README.md`](install/README.md). In short: unzip and, as administrator:

```powershell
pnputil /add-driver AmtPtpDevice.inf /install
```

**Installer** (requires the .NET 10 SDK and Inno Setup 6: `winget install JRSoftware.InnoSetup`):

```powershell
.\installer\build-installer.ps1 -Version 1.0.1
```

Output: `installer\output\MagicTrackpad2-Setup-1.0.1-x64.exe` plus a `.sha256`. The script checks the hash of the driver zip, publishes the app with the version stamped in and runs Inno Setup. The wizard images (large and small) come from `installer/make-wizard-image.py` (Pillow).

**Control panel only** (requires the .NET 10 SDK):

```powershell
cd AmtPtpControlPanel.WinUI3
dotnet publish -p:PublishProfile=win-x64-folder
```

Output: `AmtPtpControlPanel.WinUI3\bin\publish\win-x64-folder\AmtPtpControlPanel.WinUI3.exe`. The folder is self-contained (Windows App SDK and .NET included) and can be copied as is.

### Command-line options

| Option | Purpose |
|---|---|
| `--tray` | Start hidden in the notification area (used by *Start with Windows*) |
| `--preview-connect-popup` | Show the connected card without a trackpad |
| `--preview-found-popup` | Show the found card; *Pair* succeeds after 2 seconds |
| `--scan-log` | Log searching, Bluetooth link and status checks to `%TEMP%\amtptp-scan.txt` |

### Where things are

| File | Contents |
|---|---|
| `MainWindow.xaml(.cs)` | All pages and the logic behind them |
| `WindowsTouchpad.cs` | Reading and writing the Windows touchpad settings |
| `GesturePreview.cs` | The animated trackpad with fingers |
| `SettingsCard.cs` | Windows 11-style settings card, with a shield for driver settings |
| `ConnectPopup.cs` | The found and connected cards |
| `TrackpadFinder.cs` | Searching for and pairing a new trackpad |
| `TrackpadLink.cs` | Following the Bluetooth link for a fast status |
| `DeviceStatus.cs` | Working out connection, driver and battery |
| `TrayIcon.cs` | Notification area icon, menu and notifications (own P/Invoke, no extra packages) |
| `AppLifetime.cs` | Single instance, start with Windows |
| `Resources/make-icon.py` | Draws the trackpad icon and the image for the cards |
| `installer/` | Inno Setup script, build script and wizard image |

App preferences live in `HKCU\Software\AmtPtpControlPanel`. Driver settings live under the `Parameters` keys of `AmtPtpHidFilter` (Bluetooth) and `AmtPtpDeviceUsbUm` (USB) in `HKLM`.

## License and credits

GPLv2, see [`LICENSE`](LICENSE). The driver and the original control panel are by [Vito Plantamura](https://github.com/vitoplantamura/MagicTrackpad2ForWindows), based on the work of [imbushuo](https://github.com/imbushuo/mac-precision-touchpad) and others. The original README with all credits is in [`README.upstream.md`](README.upstream.md).

Apple and Magic Trackpad are trademarks of Apple Inc. This is an independent project, not made, supported or endorsed by Apple.
