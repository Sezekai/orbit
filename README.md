# Orbit

A file explorer for Windows, with a phone app, made for moving a lot of files: between drives, and between the phone and the PC.
It really moves them (the originals go once the copy has been checked), skips any file that can't be moved, says why, and carries on.
What it's for and what was decided is in [PRODUCT.md](PRODUCT.md).

## Install and update

1. Download `Orbit-v<version>-windows.zip` from the [latest release](https://github.com/Sezekai/orbit/releases/latest).
2. Unzip it where you keep your apps (for example `E:\Pictures`). The program is `Orbit\App\Orbit.exe`. No install, no admin rights.
3. **Updating:** Settings → Updates (or Tether). It asks first, shows the download, checks it, swaps the `App` folder and opens again.

## The phone app

`Orbit-v<version>-android.apk` is in the same release.

1. Install it on the phone and allow access to all files when it asks.
2. On the PC: Settings → Phone shows a six-digit code. On the phone: ☰ → **Pair with the PC**, choose the PC, type the code.
   If Windows asks about the firewall, allow private networks. If the phone uses a VPN, allow local network connections in it.

Orbit has to be open on the PC (Tether can open it, or turn on Settings → General → Keep Orbit running in the background).
The PC runs every transfer, so the phone can be locked meanwhile. Updates: the phone's Settings → Updates.

A phone plugged in by cable (with "File transfer" chosen on it) also shows up in the PC app's sidebar, without the phone app.

## How a move works

1. On the same drive, Windows just renames the file: instant.
2. Between drives or devices, each file is copied under a temporary name, checked, given its real name and its original date, and
   only then is the original removed. **Quick check** (the size) is the default; **Full check** reads the copy back and compares every byte.
3. A file that can't be moved stays where it is. The reason is in the log and the history, with **Try again**, and **Fix the names and
   try again** when the name or the length of the path was the trouble.
4. Files that are already there: one question for all of them, or compare each and choose Skip, Overwrite or Keep both.
5. If a phone disconnects, Orbit waits for it and carries on. If the PC or Orbit stops, it offers to carry on next time.

## Using it

- **Panes:** one to start with; **+ Pane** (Ctrl+N) adds more. Up to three sit side by side, four or more make a grid. Each has tabs.
- **Sidebar:** pinned folders (drag one in), this PC, drives, phones, and the **shelf**, which collects files from several folders. The arrows open folders up like a tree.
- **Views:** View → Save this view keeps everything about how a folder looks, as the default for all folders or only for that one. Other changes last until you leave the folder.
- **Home screen:** arrange the panes, then Panes → Set as the home screen. Orbit always opens to it. After a crash it offers the panes you had.
- **Log:** at the bottom, closed until you open it; drag its edge to resize.
- **Also:** bulk rename, compare two panes, flat view, folder sizes, preview panel, quick preview (Space), instant filter, saved
  layouts, undo, speed limit, removing folders left empty, what's using a file, and keeping the PC awake.
- **Appearance:** six themes, and every colour can be changed and saved as your own theme.

| Keys | |
| --- | --- |
| Ctrl+Tab, Ctrl+Shift+Tab | next, previous pane |
| Mouse back, forward | back, forward in the selected pane |
| Middle button and drag | scroll quickly |
| Letters | jump to a name |
| Ctrl+X, C, V, Z | cut, copy, paste, undo |
| F2, Del, Ctrl+Shift+N | rename, delete, new folder |
| Space | quick preview |
| Ctrl+1 to 6, Ctrl+wheel | views and sizes |
| Shift+wheel | sideways, when columns are too wide |
| Ctrl+F, Ctrl+Shift+F | filter this folder, search subfolders |

All of them are in Settings → Shortcuts.

## Where things live

| What | Where | Change it in |
| --- | --- | --- |
| Settings, themes, pinned folders, history, paired phones, logs | `%LOCALAPPDATA%\Orbit` | Settings → Storage |
| Copies made when you open a file that's on a phone | `%TEMP%\Orbit` | Settings → Storage (Clear) |
| The program | `Orbit\App` | replaced by each update |
| On the phone: the paired PC, its look and choices | the app's own storage | |

## Building

GitHub Actions does everything (`.github/workflows/build.yml`): engine tests, the Windows app and its self-test (with pictures of every
screen, in the `selftest` pre-release), an update test, the phone app's tests, and the signed APK. A push to `main` publishes the version in
`src/Orbit.App/Orbit.App.csproj`, with `notes/v<version>.md` as its notes.

- `src/Orbit.Core`: the engine (moves, checks, history, undo). No Windows parts, so `dotnet run --project tests/Orbit.Tests` works anywhere.
- `src/Orbit.App`: the WPF app, phones by cable (WPD), and the server the phone app talks to.
- `phone`: the Flutter app. `phone/test/link_test.dart` runs the PC's Wi-Fi code against the phone's real file server.
- Secrets for signing: `ANDROID_KEYSTORE_B64` (or `ORBIT_KEYSTORE_B64`) and `ANDROID_KEYSTORE_PASSWORD` (or `ORBIT_KEYSTORE_PASSWORD`).
