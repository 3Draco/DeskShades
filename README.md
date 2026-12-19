<p align="center">
  <img src="assets/logo/deskshades.svg" width="160" height="160" alt="DeskShades logo" />
</p>

# DeskShades

Organize your Windows desktop icons in tinted, semi-transparent boxes ("shades") – a modern, lightweight desktop organizer.

Version: 1.1.0 | Developer: 3Draco

<p align="center">
  <img src="assets/screenshots/desktop-preview.png" width="900" alt="DeskShades on the desktop: four shades in different colours, one showing icons only" />
</p>

---

## Features

1. **Tinted shades**
   - Move and resize freely; roll up to the title bar with the `—` button.
   - Four colour sliders: transparency, brightness, hue and saturation.
   - Title bar: never, on mouse-over, or always.
   - Shapes and masks (PNG, SVG or path files in `shapes\`), rounded corners, borders and drop shadow.
   - Separate fonts, sizes and colours for titles and icon labels, icon tint and opacity, icon size 50–300 % (Ctrl + mouse wheel).
   - Screen colour picker and Chameleon mode (colours adapt to the wallpaper).

2. **Quick-hide by double-click**
   - Double-click a free spot on the desktop to hide or show all shades.
   - Single shades can stay visible ("always visible").
   - The Windows desktop icons are left alone by default; optionally they are hidden as well.

3. **Explorer-like behaviour**
   - Drag & drop like on the desktop: Ctrl copies, Shift moves, right-drag asks; name clashes become `Report (2).pdf`.
   - Images and links from a web browser (or attachments from a mail program) can be dropped straight onto a shade: Windows saves them on the desktop as usual and the shade takes them over.
   - Selection across all shades, keyboard navigation, F2 rename, Del / Shift+Del, Ctrl+C/X/V, Ctrl+Z/Y (undo history of the session).
   - A selection rectangle can start inside a shade or on the free desktop and span several shades; afterwards Ctrl+C, Del etc. act on the selected shade icons.
   - Native Explorer context menu on icons, "New" menu and "Paste shortcut" on free space.
   - Recycle Bin, This PC, Network and Control Panel can live in a shade; the Recycle Bin icon shows empty/full.
   - Only files that lie directly on the desktop are ever moved or deleted. Drives and linked targets (e.g. "User files" = the whole profile, folders on other drives) are only referenced – *Delete* and *Cut* in the context menu only remove them from the shade, Ctrl+X copies them.
   - Moving a folder from another drive deletes the original only after everything was copied; if that is not possible (e.g. links inside the folder), the original is kept and it stays a copy.

4. **Snapping and layout**
   - Magnetic docking to screen edges and other shades, flush alignment of stacked shades, configurable gap.
   - Tabs per shade: rename, delete, detach into a new shade, drop onto tab headers.
   - Display profiles: the layout is stored per monitor arrangement and restored when docking/undocking.

5. **Desktop inbox**
   - Watches the desktop folder and sorts new files (screenshots, downloads …) into the main inbox.
   - Rules per shade and tab: categories (`Category:Images`, `Category:Documents` …), extensions (`.exe;.msi`) and URL patterns (`steam://rungameid/`).
   - Unfinished downloads, Office lock files and hidden/temporary files are ignored.

6. **Desktop integration**
   - Shades sit on the desktop layer behind normal windows and stay out of Alt+Tab; optionally "always on top" per shade.
   - Peek: a global hotkey (default `Ctrl + Alt + D`) brings all shades in front of all windows.
   - Tray icon: red while shades are visible, grey while they are hidden.

7. **Remote control** – command line and Touch Portal plugin, see [Remote control](#remote-control).

8. **Safety and comfort**
   - Settings in `%AppData%\DeskShades\shades.json`, saved atomically with `shades.json.bak`; damaged files are kept, not overwritten; invalid values are repaired on load.
   - Daily automatic backups (14 days) and manual snapshots.
   - Autostart with Windows, optionally as "fast start" via the Task Scheduler.
   - German and English, more languages as JSON files in `lang\`.
   - Window design: like Windows, light or dark (Windows 11 Fluent look). Shades look the same in every design.
   - Error log: `%AppData%\DeskShades\error.log` – it can contain local paths and file names; check it before sharing it.
   - Custom shapes are limited in size (images up to 50 MB / 100 megapixels, SVG and path files up to 1 MB) so a broken or huge file can't freeze DeskShades.

---

## Requirements & installation

- Windows 10 or 11 (64-bit).
- Run `DeskShades-Setup-<version>.exe`. It installs for the current user only (no administrator rights) to `%LOCALAPPDATA%\Programs\DeskShades` and includes the .NET runtime – nothing else to install.
- Updates: simply run the newer setup; DeskShades is closed cleanly first (desktop icons are restored).
- Uninstall via *Settings → Apps*. Autostart entries are removed; your settings in `%AppData%\DeskShades` are kept.
- Without the setup: build DeskShades yourself (needs the .NET 10 SDK), see [Building from source](#building-from-source).
- Autostart and the Touch Portal plugin are set up in the settings (tray icon → *DeskShades settings …*).

### How the desktop icons are hidden

DeskShades draws its own icons and moves the real desktop icons to an area of the desktop that is on no monitor; on exit they return to their original position. Recent Windows 11 builds pull icons back that lie outside the desktop area, and such a gap only exists if the monitors differ in size or are offset. With a single monitor or equally sized, flush monitors the icons stay visible (twice) – DeskShades shows a tray hint once.

Workaround: turn off *Right-click the desktop → View → Show desktop icons* in Windows and put all icons into shades. DeskShades respects this setting and never switches the icons back on. If Explorer brings icons back (e.g. when rearranging the desktop), DeskShades parks them again within a few seconds.

---

## Remote control

### Command line

For Stream Deck, shortcuts or scripts:

| Command | Effect |
| :--- | :--- |
| `DeskShades.exe --show` | Show shades |
| `DeskShades.exe --hide` | Hide shades (except "always visible") |
| `DeskShades.exe --toggle` | Toggle (like double-clicking the desktop) |
| `DeskShades.exe --peek` | Bring to front |
| `DeskShades.exe --unpeek` | Back to the desktop |
| `DeskShades.exe --toggle-peek` | Toggle front (like the hotkey) |
| `DeskShades.exe --exit` | Exit DeskShades cleanly (desktop icons are restored); does nothing if it is not running |

- If DeskShades is already running, the command goes to the running instance through a named pipe and the call returns immediately (under 0.2 s, no window). The pipe is only reachable for the same user in the same session, has no network port and accepts only these commands.
- If DeskShades is not running, it starts and runs the command – so `--hide` starts hidden.
- `--show`/`--hide` and `--peek`/`--unpeek` set a fixed state; pressing them repeatedly changes nothing.
- All commands with the full program path: settings → *Remote control*.

### Touch Portal plugin

- Actions for all shades (show/hide, bring to front) and single shades (show/hide, bring to front, pin on top), each with fixed modes and "Toggle". The shade list fills itself with the shade names at runtime.
- States: `DeskShades | Running`, `… | All shades hidden`, `… | All shades in front` (`On`/`Off`), `… | Number of shades`, plus per shade `Visible / In front / Pinned on top`. DeskShades reports every change at once – also from double-click, hotkey, tray or context menu.
- Events: `When DeskShades running / all shades hidden / all shades in front turns On|Off`, and per direction `A shade is pinned on top / unpinned / shown / hidden / comes to front / goes back to the desktop` with the shade name as local value.
- Installation: settings → *Remote control* → *Install plugin* opens `DeskShades.tpp` in Touch Portal. **Afterwards fully exit Touch Portal (tray → Exit) and start it again**, otherwise new actions and per-shade states don't work.
- Button images: Touch Portal shows plugin icons only in white. Coloured images for buttons are in `%AppData%\TouchPortal\plugins\com.draco.deskshades\buttons\`: `deskshades.png` (logo), `deskshades-shown.png` (red) and `deskshades-hidden.png` (grey). For a button that shows the state, add two events "When All shades hidden turns On/Off" with *Change button visuals → Icon*.
- If DeskShades is not running, an "all shades" action starts it.
- Plugin log: `%AppData%\DeskShades\touchportal.log`.
- **Security note:** run Touch Portal as a normal user, not "as administrator". Touch Portal keeps its plugins in a folder your user account can write to (`%AppData%\TouchPortal\plugins`), so with an elevated Touch Portal any program running under your account could replace a plugin and get administrator rights. This applies to all Touch Portal plugins, not only to DeskShades. The plugin still works with an elevated Touch Portal and starts DeskShades without administrator rights.

---

## Building from source

```powershell
# Build (.NET 10 SDK)
dotnet build src\DeskShades\DeskShades.csproj

# Run
dotnet run --project src\DeskShades\DeskShades.csproj

# Tests
dotnet test DeskShades.sln
```

- While DeskShades is running, its EXE is locked – exit DeskShades (tray icon → Exit, or `DeskShades.exe --exit`) before building again.
- Setup: `tools\build-installer.ps1` publishes a self-contained build (win-x64) and compiles `installer\DeskShades.iss` with [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`). Result: `artifacts\DeskShades-Setup-<version>.exe`.
- The build also creates the Touch Portal package `DeskShades.tpp` next to `DeskShades.exe`.
- Icons and logos (app, tray, Touch Portal buttons, `assets\logo\`) are pre-generated; their geometry and the list of output files are described in `assets\logo\logo.json`.

---

## License & disclaimer

This project is licensed under the GNU General Public License v3.0 (GPL-3.0), see [LICENSE](LICENSE).

This software is provided "as is", without warranty of any kind, express or implied. In no event shall the authors or copyright holders be liable for any claim, damages or other liability, whether in an action of contract, tort or otherwise, arising from, out of or in connection with the software or the use or other dealings in the software.

DeskShades moves, copies and deletes files on your desktop on your instruction. Use of this software is entirely at your own risk – keep backups of important data.

---

## Support

If you enjoy my work and want to support this project, you can buy me a coffee!

<a href="https://buymeacoffee.com/svendracoa" target="_blank"><img src="https://www.buymeacoffee.com/assets/img/custom_images/orange_img.png" alt="Buy Me A Coffee" width="174" height="41"></a>
