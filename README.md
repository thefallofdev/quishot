<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/quishot-white.png">
    <img src="assets/quishot-black.png" alt="quishot" width="288">
  </picture>
</h1>

<p align="center">
  Screenshots and narrated recordings for Windows and Apple silicon Macs. Mark the exact moment you want a person or an AI agent to see.
</p>

<p align="center">
  <a href="https://github.com/thefallofdev/quishot/releases/latest/download/QuishotSetup.exe"><strong>Download for Windows</strong></a> ·
  <a href="https://github.com/thefallofdev/quishot/releases/latest/download/Quishot-macOS-arm64.zip"><strong>Download for Mac</strong></a> ·
  <a href="#install">Installation</a> ·
  <a href="https://github.com/thefallofdev/quishot/raw/main/docs/Quishot-Demo.mp4">Download 20-second demo (MP4)</a> ·
  <a href="#screenshots">Screenshots</a>
</p>

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/screenshots/capture.png">
  <img src="docs/demo.webp" alt="Quishot demo showing the redesigned interface, quick menu, window capture, annotations, pinning, smooth pointer, and a recording exported with marked frames and timestamps.">
</picture>

> **New in v0.8.0:** Redesigned pure-black UI with hairline frosted borders, bundled Inter typography, grouped Settings & Preferences, and a monochrome demo backdrop across both Windows and macOS.

## Install

**Windows 11 x64** · Run [QuishotSetup.exe](https://github.com/thefallofdev/quishot/releases/latest/download/QuishotSetup.exe) and open Quishot from the desktop or Start menu. No admin rights required. Enable **Settings → Start with Windows** to start in the tray when you sign in.

Or use PowerShell with the [GitHub CLI](https://cli.github.com/). Quit Quishot before upgrading.

```powershell
gh release download -R thefallofdev/quishot -p QuishotSetup.exe
if ($?) { Start-Process .\QuishotSetup.exe -ArgumentList /S -Wait }
```

If recording components are missing, install the [Microsoft Visual C++ x64 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). Windows N editions also need the Media Feature Pack.

The installer is unsigned. Windows may show a publisher warning. You can [check the download](docs/development.md#security-and-privacy) against the SHA-256 checksum in the release.

**Mac with Apple silicon** (macOS 14+ for screenshots, macOS 15+ for recording)

1. Download [Quishot-macOS-arm64.zip](https://github.com/thefallofdev/quishot/releases/latest/download/Quishot-macOS-arm64.zip). The app is ad-hoc signed and **not notarized by Apple**. macOS may block it. Verify the ZIP against `SHA256SUMS.txt` on the same release with `shasum -a 256 ~/Downloads/Quishot-macOS-arm64.zip`. See [Apple's guidance on opening downloaded apps](https://support.apple.com/en-us/102445).
2. Quit any running preview, unzip the download, move **Quishot.app** to Applications and open it. Follow setup to allow screen recording. Microphone access is optional. macOS may ask again after an upgrade.
3. Use the **Q** in the menu bar or set up **Shift + Command + 3**. You can keep Apple's screenshot shortcut and choose another combination in Preferences. See the [Mac guide](docs/avalonia.md).

**Updates** are notification-only. Check manually in Settings or Preferences, or turn off automatic daily checks in General. No installer is downloaded or run by the checker.

## Capture

On Windows, press **Ctrl + Shift + 3**, scroll to an action and **left-click**. **Esc** cancels. Open **Settings** at the bottom of that menu or right-click the **Q** beside the clock.

Choose **Region** to drag a selection or **Screen** for the display under the pointer. **Repeat last region** takes a fresh screenshot of the same area until you quit or change displays.

To capture an open menu or tooltip, press the quick menu shortcut while it’s visible, then choose **Region** or **Screen** under Screenshot. Quishot takes a temporary snapshot before opening the menu. Direct Region and Screen shortcuts also capture before taking focus. **Esc** discards the snapshot. Recordings stay live.

**Window** and **[App](docs/screenshots/app-hover.png)** highlight the window under your pointer. Click to capture it. In **App**, press **Tab** to [choose from a list](docs/screenshots/apps.png), including windows behind other apps. Turn off **Settings → Capture → Highlight windows** to open the App list directly. Window always uses point-and-click selection.

- **Screenshots** copy immediately. Click the **pencil** on the confirmation or choose **Edit last screenshot** in the quick menu after the popup disappears. Enable **Edit after capture** to edit every time. Left-drag an arrow or right-drag a box. **Auto** picks a contrasting color for each annotation. Choose a color to keep it across tools and screenshots. Cover stays black. **Enter** updates the clipboard and the original PNG if available. **Esc** cancels the edit. The original may remain in clipboard history.
- **[Pin last screenshot](docs/screenshots/pin.png)** keeps a floating reference above other windows. Use the quick menu or the pin beside the pencil. Pin multiple images, drag to move, scroll to resize, and double-click to reset the size. Hover for **×** or press **Esc** on the active pin. Quishot hides pins during capture.
- **Edit and pin** use the last confirmed screenshot, even after you copy text or record a video. Quishot keeps it and any open pins in memory until you quit. Both shortcuts start unassigned.
- **Clipboard only** — turn off **Settings → Capture → Save screenshots** to skip PNG files, including edits. Paste the image directly. File paths and agent ZIPs require a saved capture. Recordings and marked frames still save normally.
- **Privacy mode** opens screenshots and text selections on the Cover tool before anything is saved or copied. Drag to hide sensitive pixels, then press **Enter** to confirm or **Esc** to discard. Redaction is manual. Video and marked frames are separate and receive no redaction.
- **[Copy text](docs/screenshots/copy-text.png)** runs locally with Apple Vision or Windows OCR. On Windows, press **Ctrl + Shift + 2** and drag around text to copy it without saving a file. You can also choose Copy text in the quick menu, editor or screenshot confirmation. Check the result before pasting code.
- **Recordings** center a contrasting ring around the visible pointer. The tip shows where you click. Turn on **Microphone** for narration. Open the quick menu to mark a moment or stop. Each mark saves a still frame and a timestamp. After stopping, click **Play** in the confirmation to open the video in your default player.
- **Video quality** in **General → Recording** defaults to **Standard**. **High** targets twice the bitrate and **Maximum** targets four times the bitrate. These settings can keep moving text clearer at the cost of larger files. Resolution and frame rate stay the same.
- **[Demo background](docs/screenshots/demo.png)** frames a Window or App recording on a soft gradient. **Smooth pointer** eases the recorded arrow along your path, including clicks and drags. Fast actions can lead the arrow slightly. Both effects run live and are off by default.
- **For agent** copies the local path and marked moments. Choose **Export for agent** in the quick menu to save and copy a ZIP of your latest capture, marked frames and a timeline with relative paths. Paste or attach it to share. Turn off **Include video in ZIP** to send just the frames and timeline for a recording with marks.

Quishot saves to **Pictures → Quishot** by default and never uploads your captures. Check whether your folder or Windows clipboard syncs to other devices before capturing sensitive information.

In Settings, **General** controls the folder, startup, editor and recording. **Capture** controls screenshot saves, region memory, privacy, window highlighting and ZIP contents. **Shortcuts** lets you assign keys for edit, pin, repeat and export or press **Backspace** to disable a shortcut.

<details>
<summary>All shortcuts</summary>

| Ctrl + Shift + | Action |
| --- | --- |
| 2 | Copy text from a region |
| 3 | Quick menu |
| 4 / 5 / 6 | Capture region / window / screen |
| 7 | Start or stop recording |
| 8 | Mark a moment |
| 9 | Copy details for an agent |

</details>

## Screenshots

| Quick menu | App hover | Region selection |
| --- | --- | --- |
| [![Edit last screenshot in the quick menu](docs/screenshots/quick-menu.png)](docs/screenshots/quick-menu.png) | [![Hover to select an app or press Tab for the list](docs/screenshots/app-hover.png)](docs/screenshots/app-hover.png) | [![Select a region](docs/screenshots/region.png)](docs/screenshots/region.png) |
| **Editor** | **Recording setup** | **Pointer highlight** |
| [![Auto contrast for arrows, boxes and numbered steps](docs/screenshots/editor.png)](docs/screenshots/editor.png) | [![Demo background, smooth pointer and microphone switches](docs/screenshots/record.png)](docs/screenshots/record.png) | [![Adaptive cursor ring in a recorded frame](docs/screenshots/pointer.png)](docs/screenshots/pointer.png) |
| **Mark a moment** | **Agent handoff** | **Settings** |
| [![Recording controls](docs/screenshots/recording.png)](docs/screenshots/recording.png) | [![Copy for an agent](docs/screenshots/handoff.png)](docs/screenshots/handoff.png) | [![General settings and Start with Windows](docs/screenshots/settings.png)](docs/screenshots/settings.png) |
| **Tray menu** | **Edit or copy text** | **Demo background** |
| [![Quishot tray menu](docs/screenshots/tray.png)](docs/screenshots/tray.png) | [![Edit or copy text from the screenshot confirmation](docs/screenshots/copy-text.png)](docs/screenshots/copy-text.png) | [![Recorded window with a gradient backdrop](docs/screenshots/demo.png)](docs/screenshots/demo.png) |
| **Window highlight** | **Privacy review** | **Capture settings** |
| [![Hovering a visible window](docs/screenshots/window.png)](docs/screenshots/window.png) | [![Cover before copying](docs/screenshots/privacy.png)](docs/screenshots/privacy.png) | [![Region, privacy, highlighting and export controls](docs/screenshots/settings-capture.png)](docs/screenshots/settings-capture.png) |
| **Pinned screenshot** | **App list** | **Shortcuts** |
| [![Pin a floating reference](docs/screenshots/pin.png)](docs/screenshots/pin.png) | [![Choose a covered app](docs/screenshots/apps.png)](docs/screenshots/apps.png) | [![Configurable shortcuts](docs/screenshots/shortcuts.png)](docs/screenshots/shortcuts.png) |

[Build and test](docs/development.md) · [Resource use](docs/development.md#resource-use) · [Code signing policy](docs/development.md#code-signing-policy) · [MIT license](LICENSE)
