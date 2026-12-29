<p align="center">
  <img src="assets/dropzone.svg" width="112" alt="Dropzone logo: two cards dropping into a tray" />
</p>

<h1 align="center">Dropzone</h1>

<p align="center">
  A floating shelf for Windows. Drop files, images, links and text on it, then drag them out where you need them.<br />
  Your files stay where they are, and nothing leaves your computer.
</p>

<p align="center">
  <a href="https://github.com/samanjoy2/dropzone/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/samanjoy2/dropzone?style=flat-square&amp;color=6cb6ff&amp;label=release" /></a>
  <a href="https://github.com/samanjoy2/dropzone/releases/latest"><img alt="Download for Windows" src="https://img.shields.io/badge/download-Windows-6cb6ff?style=flat-square" /></a>
  <img alt=".NET 10 LTS" src="https://img.shields.io/badge/.NET-10_LTS-4adea8?style=flat-square" />
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-273e43?style=flat-square" /></a>
</p>

<p align="center">
  <a href="#download"><strong>Download</strong></a>
  · <a href="#what-you-can-do">Features</a>
  · <a href="#screenshots">Screenshots</a>
  · <a href="#getting-started">Getting started</a>
  · <a href="#make-it-yours">Settings</a>
  · <a href="#speed">Speed</a>
  · <a href="#privacy">Privacy</a>
  · <a href="#build-from-source">Build from source</a>
</p>

![The black settings window beside the shelf, which holds a PDF, pictures, a spreadsheet, a link and a note](assets/screenshots/hero.png)

## Download

Get the newest version from the [latest release](https://github.com/samanjoy2/dropzone/releases/latest). Under **Assets**, choose one file:

| File | Size | Choose it if |
| --- | --- | --- |
| `Dropzone-<version>-setup.exe` | 41 MB | You want it installed, with a Start menu entry and an uninstaller. **Best for most people.** |
| `Dropzone-<version>-standalone.exe` | 64 MB | You want one file that runs from anywhere, with nothing to install. |
| `Dropzone-<version>-needs-dotnet10.exe` | 1 MB | You already have the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). |

Dropzone needs 64-bit Windows 10 or 11, and no administrator rights. It is not signed yet, so Windows may say the publisher is unknown.

### Updating

Run the new setup file over the old version. It closes Dropzone, replaces it and keeps your shelves and settings. With the single files, quit Dropzone and replace the file.

To remove it, use **Settings → Apps → Installed apps** in Windows. You are asked whether to delete your shelves too.

## What you can do

| | |
| --- | --- |
| **Collect anything** | Drop files, folders, images, links and text, from Explorer or your browser. Press Ctrl+V to paste, or let the shelf collect everything you copy. |
| **Drag it all out** | Take one item, a selection or the whole shelf into a folder, an email or an upload page. |
| **Call it when you need it** | Shake the mouse while dragging and the shelf comes to your cursor. Or press Ctrl+Shift+Space. |
| **Keep it out of the way** | The shelf folds into a small tab at the edge of the screen, and hides in full-screen apps. Slide the tab to any height, side or corner. |
| **Use several shelves** | One for each task, each with its own name and colour. Hold a drag over a tab to switch. |
| **Look before you open** | Press Space to preview images, PDFs, code, text, folders and links. |
| **Work on many at once** | Copy or move to a folder, zip together, or send to another shelf. |
| **Find things quickly** | Items are grouped into documents, images, code, links and more. |
| **Change your mind** | Removing items can be undone with Ctrl+Z. |

## Screenshots

<p align="center">
  <img src="assets/screenshots/motion.gif" width="396" alt="The shelf changing from list to grid, taking a drop, changing colour, switching shelves and folding into the screen edge" />
</p>

![Grid view, the hint shown while dragging, and the undo message after removing two items](assets/screenshots/views.png)

![A light theme, a midnight theme with square corners and larger text, and an empty shelf](assets/screenshots/themes.png)

<details>
<summary><strong>More settings</strong></summary>

![Appearance settings in the light theme and behaviour settings in the dark theme](assets/screenshots/settings-light.png)

</details>

The screenshots show version 1.0.0 with invented files.

## Getting started

1. Start Dropzone. The shelf opens at the right edge of the screen.
2. Drag something onto it. When you move away, it folds into the edge. Click the tab to open it again, or drag something to it.
3. Drag the items out again wherever you need them.

| Keys | What they do |
| --- | --- |
| **Ctrl+Shift+Space** | Show or hide the shelf, in any app |
| **Space** / **Enter** | Preview / open |
| **Ctrl+V** / **Ctrl+C** | Paste onto the shelf / copy from it |
| **Ctrl+A** / **Delete** / **Ctrl+Z** | Select everything / remove from the shelf / undo |
| **Ctrl+Tab** | Next shelf |
| **Shift** while dragging out | Move the files instead of copying them |
| **Esc** | Put the shelf away |

## Make it yours

Open the settings with the gear on the shelf. Every change shows on the shelf at once.

| Settings | What is there |
| --- | --- |
| **Appearance** | Dark, light or automatic. Ready-made or custom background and accent colours, glow, corners, opacity, text size, row height and animation speed |
| **Shelves** | A colour for each shelf, list or grid, category filters, and removing items after dragging them out |
| **Behaviour** | Left edge, right edge or floating, when to fold away, full-screen apps, shake and clipboard collecting |
| **Shortcut** | Your own global shortcut |
| **General** | Start with Windows, the data folder and your version |

Text colours adjust to your background, so any colour you choose stays readable.

## Speed

Dropzone is a native WPF app with no added packages. Measured on one Windows 11 computer with a 180 Hz display. The first two rows are with 500 items on the shelf, the last two with nine:

| | |
| --- | --- |
| **Animations** | 5.6 ms for a typical frame, the full speed of the display. The slowest single frame took 33 ms. |
| **At rest** | The drawing loop stops. Five seconds of idling used 31 ms of processor time. |
| **Start** | 0.6 to 0.9 seconds |
| **Memory after starting** | About 145 MB, or 220 MB for the standalone file, which unpacks itself in memory |

Movements use springs that keep their speed when you interrupt them. If animation effects are turned off in Windows, Dropzone does not animate.

## Privacy

| Data | Where it goes |
| --- | --- |
| **Files you drop** | They stay where they are. The shelf only remembers their location. |
| **Pasted images, ZIPs and files from the browser** | `%LOCALAPPDATA%\Dropzone\stash`, until you remove them from the shelf |
| **Shelves and settings** | `%LOCALAPPDATA%\Dropzone\state.json` |
| **Clipboard** | Collected only if you turn it on. Anything a password manager marks as private is skipped. |

Dropzone has no account, no tracking and no update check, and it makes no network requests of its own.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/samanjoy2/dropzone.git
cd dropzone
dotnet run --project src/Dropzone -c Release
```

Run the checks, or build the downloads into `dist`. The setup file needs [NSIS 3](https://nsis.sourceforge.io):

```powershell
dotnet run --project src/Dropzone.Checks -c Release
powershell -ExecutionPolicy Bypass -File tools/publish.ps1
```

Pushing a tag such as `v1.0.0` runs the checks, tests the setup file and publishes a release, with notes from `docs/releases/1.0.0.md`.

### Project layout

```text
src/Dropzone/Motion/     Springs and the frame loop
src/Dropzone/Model/      Shelves, items, settings and saving
src/Dropzone/Native/     Windows: drag and drop, thumbnails, PDF, tray, shortcuts
src/Dropzone/UI/         Shelf, settings, preview and colours
src/Dropzone.Checks/     Checks, frame timing and the screenshots on this page
tools/                   Publishing, the setup program and the app icon
```

## Help

- [All releases and what changed](https://github.com/samanjoy2/dropzone/releases)
- [Report a problem or suggest something](https://github.com/samanjoy2/dropzone/issues)

If Dropzone stops unexpectedly, it leaves `error.log` in its data folder. Remove private file names before sharing it.

## Credits and license

Dropzone is released under the [MIT license](LICENSE).

The motion is written from scratch in C#, with ideas from web libraries that cannot run in WPF: springs that keep their speed from [Ola](https://github.com/franciscop/ola) and [Motion](https://github.com/motiondivision/motion), layout glides from Motion, and staggered lists from [anime.js](https://github.com/juliangarnier/anime). None of their code is included.
