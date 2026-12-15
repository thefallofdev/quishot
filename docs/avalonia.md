# Quishot

Quishot for Apple silicon Macs shares its Avalonia interface with a separate Windows 11 x64 preview. Screenshots require macOS 14 or newer. Recording requires macOS 15 or newer. The Windows installer still ships the WPF app.

## Try it

1. Open **Quishot**. Select **Region**, **Window**, **App** or **Screen** and press **Capture**.
2. Drag a rectangle in either direction, including across displays, or click a highlighted window. **App** also offers **Tab** for a list of windows, including covered ones. Turn off **Highlight windows** in Capture preferences for direct access to the list. **Esc** cancels. With multiple displays, the panel’s **Screen** command lets you choose one. The global Screen shortcut uses the pointer’s display.
3. Paste the screenshot. With **Save screenshots** on, look in **Pictures → Quishot** for the PNG. Turn the switch off before capture for clipboard only. **Save PNG** can save that image later.
4. **Export for agent** saves a ZIP and copies the file. It contains `screenshot.png` and `timeline.txt`. The double-square button copies a local description with the absolute path. The folder button opens the capture directory.

### Review, edit and copy text

- **Privacy mode** in **Preferences → Capture** opens screenshots and text selections on **Cover** before writing anything to disk or the clipboard. Drag over sensitive pixels and press Enter to approve, or Esc to discard. Redaction is manual. Review the result carefully. Videos and marked frames are outside this review.
- With **Edit after capture** on and privacy off, the original is copied before the editor opens. It may remain in clipboard history. You can also click the pencil in the confirmation or use **Edit last screenshot** later. Draw arrows, boxes, freehand strokes, numbered steps and opaque covers. Right-drag to draw a box. Choose Auto for contrast or pick a color. Use Command-Z and Shift-Command-Z on Mac. Enter confirms, including updating the original PNG if it is still current.
- **Copy text** in the quick menu selects an area. The screenshot confirmation can copy text from a screenshot. In the regular editor, **Copy text** reads the visible edits and keeps the editor open. In privacy mode, approve the review before copying. Recognition runs locally using Apple Vision or Windows OCR. Verify the result before using it.
- **Pin last screenshot** creates a floating copy. Drag to move it, scroll to resize, double-click to reset, or use the close button or Esc. Multiple pins can stay open. They hide during capture. The last screenshot stays available for editing and pinning after you record a video.

### Record and mark moments

Choose **Preferences → General → Recording → Video quality** before starting. **Standard** is the default. **High** targets twice the bitrate and **Maximum** targets four times the bitrate for more detail in motion and larger files. The capture dimensions and frame rate stay the same.

1. Select **Record**, choose **Region**, **Window**, **App** or **Screen**, and turn on **Microphone** if you want narration. The microphone defaults to off. Choose an input in **Preferences → General** or keep the system default. Recordings exclude system audio. Allow microphone access on the first narrated recording.
2. Press **Record**. Drag a region, select the window or choose a screen. A window recording follows the selected window when another window covers it. Region and screen recordings include anything visible in that area.
3. Click **Mark a moment** during recording to save a PNG with its timestamp. Click **Stop** to finalize the MP4 and copy it as a file. Click **Play** in the confirmation to open the recording in your default player. Open the captures folder to find the video and, when marked, its numbered PNGs and local text summary.
4. **Export for agent** saves a ZIP and copies the file. Clear **Include video in ZIP** after marking a moment to export only the frames and timeline. This also leaves narration out of the ZIP. Review all files before sharing.

On macOS, a contrast ring tracks the pointer. **Smooth pointer** eases the recorded arrow and **Demo background** frames an individual Window or App recording on a gradient. Both effects start off. Watch the microphone meter and the no-signal warning while narrating. A recording uses one H.264 video track and optional AAC narration. The capture area is scaled to fit 4096 × 2304 when necessary.

Screenshot saving starts on and remembers your choice. The system clipboard and Pictures folder can sync independently.

### Menu and shortcuts

Close the capture bar to leave Quishot running in the Mac menu bar or Windows system tray. Choose **Capture bar** to reopen it. **Quit Quishot** is available in the menu and Preferences. During a recording the menu offers **Mark a moment** and **Stop recording**.

On Mac, **⇧⌘3** opens the quick menu. If macOS already uses it, click **Keyboard settings** in the setup card. Under **Keyboard → Keyboard Shortcuts → Screenshots**, uncheck only **Save picture of screen as a file** and click **Done**. Quishot detects the change while running. Other screenshot shortcuts stay available. To restore the original shortcut, quit Quishot and recheck the same box. Quitting or removing Quishot leaves your macOS settings as you chose them.

To keep Apple's shortcut, click **Change shortcut** and assign a different combination or press Backspace to turn it off. The Windows preview starts with all global shortcuts off. Both apps store their own settings separately from the Windows release.

The quick menu opens near the pointer. Use the mouse, scroll wheel or arrow keys to select an action. Enter confirms and Esc cancels. **Repeat last region** uses the last confirmed region in this session until the display configuration changes.

On Mac, open a site information popup in your browser, press **⇧⌘3**, then choose **Region**. The image behind the quick menu should still show the popup. Region, Screen, Copy text and Repeat last region use the snapshot taken before the menu opened. Window and App capture an individual window separately. Selecting a recording discards the snapshot and starts a live capture.

Use the gear on the capture bar to open **Preferences**. **General** includes the save folder, login option and recording choices. **Capture** controls saving, region reuse, review, highlighting and video in exports. **Shortcuts** edits global keys. Open at login is opt-in.

### Updates

Use **Check for updates** in Preferences. The result appears there even when the capture bar is hidden. Turn off **Check for updates automatically** under General to stop background requests. Manual checks still work. Automatic checks run at most once per 24 hours while idle. An available build adds a quiet **View release** link. It opens the project’s GitHub page for that release. Nothing installs automatically. Private local builds do not appear on GitHub.

The shared checker requests the 30 most recent public release entries. It sends no capture, local file path, account ID or clipboard data. It caches the last attempt and matching tag in the app’s local data folder. A failed background request stays quiet. Manual checks can retry immediately.

For a future GitHub release, use a version tag like `v0.7.0-preview.2` marked as a prerelease, or `v0.7.0` for a final release. The app looks for its own uploaded ZIP, either `Quishot-macOS-arm64.zip` or `Quishot-Preview-win-x64.zip`. A Windows installer alone cannot trigger a preview notice. Keep the build version and tag in sync.

## Build locally

Use the .NET 10 SDK and Python 3. On the Mac select an Xcode toolchain with Swift and the macOS 15 or newer SDK. Windows recording requires Media Foundation and the Visual C++ x64 runtime. Build on the target OS. Both desktop packages include the .NET runtime. The packager creates a ZIP beside the app under `artifacts`.

```powershell
dotnet run --project Quishot.Core.Tests -c Release
py tools/preview.py
& ".\artifacts\Quishot-Preview\Quishot.Desktop.exe"
```

On macOS run these commands in Terminal.

```zsh
dotnet run --project Quishot.Core.Tests -c Release
python3 tools/preview.py
open "artifacts/Quishot.app"
```

The default Mac package uses ad-hoc signing. **For repeated development on a Mac with an existing Apple Development identity**, run `python3 tools/preview.py --apple-development` in a local Terminal instead. That uses the Mac’s Keychain to sign the bundle with a consistent identity. Use the same option on subsequent builds. Keep the development-signed ZIP private. The packager verifies its signature after extraction. This does not notarize the app.

During setup, grant Quishot access in **System Settings → Privacy & Security → Screen & System Audio Recording** and reopen it. A new ad-hoc build or a change of identity can invalidate the previous approval. If the switch is enabled but macOS rejects the new code signature, quit Quishot and run `tccutil reset ScreenCapture com.thefallofdev.quishot`. This revokes only the preview’s screen capture approval. Reopen the same build, capture, and approve it again.

## Verification

The desktop workflow builds both packages and tests the shared library on pull requests, main and version tags. It does not publish either package. The original Windows workflow still checks the installer. The following checks require a logged-in desktop.

- `--check-preview` renders the control panel and briefly opens a blank picker to check its screen alignment.
- `--check-freeze` on a Mac opens an independent native popup that closes on focus loss. It compares the captured pixels for direct and quick menu Region and Screen, checks the visible menu backdrop and cancels privacy review without publishing a capture. After building the app, run `xcrun swiftc tools/PopupSource.swift -o artifacts/PopupSource` and then `open -nW --env "QUISHOT_TEST_POPUP=$PWD/artifacts/PopupSource" artifacts/Quishot.app --args --check-freeze`. Keep the display unobstructed and the pointer on the test display.
- `--check-speed` times opening the quick menu and switching to Region, cancels six selections and checks fast drags on the Mac recording picker.
- `--check-shell` exercises the native menu, reopening the hidden panel, shortcut conflicts and changes, quick menu navigation and saved settings. It registers a temporary shortcut and stores isolated settings and screenshots. On Mac, when ⇧⌘3 is free, it reserves and releases that combination, waits for Quishot to acquire it, and sends a press and release to the app's own handler. No keystrokes go to other apps. It leaves system shortcuts and login items alone. Quit any other preview first so the test can check the default binding.
- `--check-layout` renders the screenshot, recording, live controls, export and update states at 100%, 125%, 150% and 200%. It checks for clipped labels, a 414 × 220 screenshot panel and a 414 × 258 Mac recording panel, and centered text and icons using rendered pixels. It also checks that the active recording strip is 237 ? 54 without a microphone and 350 ? 54 with narration. The switches use test values only. No microphone or clipboard access is needed.
- `--check-layout-native` adds a direct capture of the preview’s own window in each base state. Use the packaged app on each platform. On macOS this needs screen recording permission. Compare `photo-native.png` and `record-native.png` with the Windows reference in `artifacts/proof` from the WPF `--ui` check. Check the tab and action rows even when a font or theme change leaves the outer dimensions unchanged.
- `--check-features` uses a synthetic document to check local OCR before and after redaction, privacy cancellation, undo and redo, editor pixels, pins, confirmation, app selection and a synthetic mixed-density desktop. It verifies that the five toolbar icons sit above the image, automatic ink has a contrasting outline and Copy text leaves edits available. It checks the clipboard change count and leaves the real clipboard alone.
- `--check-effects` on Mac records the isolated test window with a synthetic pointer trajectory and checks the finished video clipboard item. **It replaces the clipboard.** Run `python tools/verify_movie.py <test-zip> --effects` to check the gradient and pointer positions in the encoded frames against both marks.
- `--check-live` displays a red and blue test window, takes real native frames, drives the picker’s selection handlers, and checks cancellation, native pixel sizes, clipboard-only capture, a saved PNG, App list selection, an isolated window, an edit, and the flattened image inside the exported ZIP. **It replaces the clipboard**, so save any important contents first. Keep the test pattern unobstructed. The script does not automate the OS permission prompt.
- `--check-video` records only the test window with the microphone off, changes its color, marks two frames and checks the saved MP4, text summary and ZIP. It uses the native menu to mark the first frame and stop the recording. On a machine with FFmpeg and FFprobe, run `python tools/verify_movie.py <test-zip>` to compare decoded video pixels with both marked PNGs.
- `--check-mic` is an opt-in test that records a few seconds of **real microphone audio** with the test window. It skips ZIP export. Check the MP4 locally for audio level and duration, then delete that test MP4. Do not share it.
- `--check-updates` checks GitHub from the real app, then displays a simulated newer version using an isolated test cache. For an optional live feed test of the Windows installer listing, run `dotnet run --project Quishot.Core.Tests -c Release -- --github`. The default shared tests use simulated feeds and a controllable clock.

```powershell
$check = Start-Process -FilePath ".\artifacts\Quishot-Preview\Quishot.Desktop.exe" -ArgumentList "--check-live" -PassThru -Wait -WindowStyle Hidden
$check.ExitCode
Get-ChildItem "$env:LOCALAPPDATA\QuishotPreview\checks\*\result.txt" | Sort-Object LastWriteTime -Descending | Select-Object -First 1 | Get-Content
```

```zsh
open -nW "artifacts/Quishot.app" --args --check-live
cd "$HOME/Library/Application Support/QuishotPreview/checks"
cat "$(ls -t | head -1)/result.txt"
```

Check for a final `PASS` line. Each run has its own directory with the panel render and, for a successful live run, the test images and agent ZIP. Test manual pointer targeting and keyboard navigation separately.

## Working on both platforms

- Put portable capture metadata, file checks and ZIP behavior in `Quishot.Core`. The WPF release and Avalonia preview both reference it. Add regression cases to `Quishot.Core.Tests`.
- Keep the panel, selection logic and clipboard flow in `Quishot.Desktop`. The Windows adapter shares the Windows Graphics Capture implementation with the release. The Mac adapter builds the Swift ScreenCaptureKit bridge with the local SDK.
- Test changes to native capture on both desktops before release. Follow the [Windows verification steps](development.md) for changes shared with the WPF app.

## Release verification

The desktop workflow builds both ZIPs on native runners. The preview artifacts contain separate checksum files. Verify each before combining packages. For a public release, use the CI-built Mac ZIP with an ad-hoc signature. It requires Apple silicon and macOS 14 or later, has no notarization, and may be blocked by Gatekeeper. Keep Apple Development builds private. A GitHub build attestation cannot confer Gatekeeper approval.

1. Check that the version in the project matches the intended preview tag. Mark preview releases as prereleases. Keep the Windows stable installer out of preview releases.
2. Download both preview artifacts from the same successful tag run into separate directories. Run `gh attestation verify <file> --repo thefallofdev/quishot --source-ref refs/tags/<tag> --signer-workflow thefallofdev/quishot/.github/workflows/preview.yml` for each ZIP. Replace the placeholders with the actual filename and tag.
3. From the project root, run `python tools/checksums.py --verify <file>` for each ZIP against its original manifest. Place the verified files in a single staging folder. Generate one manifest with `python tools/checksums.py stage/Quishot-macOS-arm64.zip stage/Quishot-Preview-win-x64.zip`. Run the same command with `--verify`. Include any other final release assets in both commands.
4. Attach the complete set, including `SHA256SUMS.txt`, to a draft before publishing. Immutable releases lock the assets and tag when published. Correct mistakes with a new version.
