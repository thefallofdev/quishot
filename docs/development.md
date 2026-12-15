# Build and test

For the separate Windows and Apple silicon capture and recording app, see [Mac and Windows preview guide](avalonia.md).

Use 64-bit Windows 11 with Media Foundation, the Visual C++ x64 runtime, the .NET 10 SDK and Python 3. Install NSIS 3 to build the installer. The packager looks for `makensis` on PATH or in its usual Program Files folder, and accepts a `MAKENSIS` override.

```powershell
dotnet build tests -c Release -p:Platform=x64 -warnaserror
py tools/package.py --installer
```

The output is `artifacts\QuishotSetup.exe`. Omit `--installer` to produce only the portable folder under `artifacts\Quishot`. Keep its third-party notices beside the executable. The self-contained build includes .NET. Recording uses Windows Graphics Capture, Media Foundation and [ScreenRecorderLib](https://github.com/sskodje/ScreenRecorderLib).

## Local checks

Quit Quishot first. Use an unlocked desktop at 100% scaling with FFmpeg and FFprobe on PATH. These interactive checks briefly cover a display and move the pointer. The packaged tests send real input and use the clipboard. Save important clipboard contents first. Test files stay under `artifacts`.

```powershell
dotnet run --project tests -c Release -p:Platform=x64 -- --ui
dotnet run --project tests -c Release -p:Platform=x64 -- --ocr
dotnet run --project tests -c Release -p:Platform=x64 -- --contrast
dotnet run --project tests -c Release -p:Platform=x64 -- --demo
dotnet run --project tests -c Release -p:Platform=x64 -- --pointer
dotnet run --project tests -c Release -p:Platform=x64 -- --quality
dotnet run --project tests -c Release -p:Platform=x64 -- --sources
dotnet run --project tests -c Release -p:Platform=x64 -- --capture
dotnet run --project tests -c Release -p:Platform=x64 -- --package
dotnet run --project tests -c Release -p:Platform=x64 -- --package-demo
dotnet run --project tests -c Release -p:Platform=x64 -- --workflows
dotnet run --project tests -c Release -p:Platform=x64 -- --region-lifetime
dotnet run --project tests -c Release -p:Platform=x64 -- --app-picker
dotnet run --project tests -c Release -p:Platform=x64 -- --popup
dotnet run --project tests -c Release -p:Platform=x64 -- --pins
dotnet run --project tests -c Release -p:Platform=x64 -- --security
```

- The `--ocr` and `--package` checks use the English Windows OCR language pack and compare actual recognized text. The app uses your Windows language preferences and falls back to an installed recognizer.
- `--contrast` checks flattened annotations and decodes the recorded ring in a light/dark transition. `--demo` checks window isolation, framing and motion. `--package-demo` toggles both effects, drives the mouse along two curves and tracks the arrow in the encoded video.
- `--pointer` records a moving pointer over a still window with and without the demo background. It checks frame timing, duplicate rings, exits and re-entry in the saved MP4s without moving your mouse.
- `--quality` checks all three General settings in an isolated profile and measures the encoded bitrate of the same scrolling text at each level. Use a 100% display for the 1294 × 974 fixture.
- `--package-demo` also checks the Play button in the recording confirmation. Add `--play` to open the test MP4 in your default player.
- `--workflows` exercises review and cancel, OCR after redaction, repeat capture, screenshot ZIPs, optional shortcuts and overlapping windows. `--package` also verifies the contents of full and frames-only ZIPs.
- `--region-lifetime` captures a 1216 × 687 test pattern with editing off. It checks the saved and copied pixels, automatic dismissal, Windows tray registration, repeated hotkeys and reopening the original capture bar. Use a primary work area of at least 1320 × 780.
- `--app-picker` checks hover selection, Tab access to a covered window, recording, the disabled setting and a clean exit through Settings.
- `--popup` opens Settings through the quick menu with the capture bar both visible and hidden. It checks that closing Settings restores the prior state. It compares the visible menu backdrop and both quick menu and direct region screenshots against a popup that disappears when it loses focus. It also checks microphone selector focus, one-off edits, cancellation, and clipboard-only screenshots with automatic editing and privacy review.
- `--pins` reopens a screenshot after the popup expires, verifies edited pixels and file handling, and exercises pinning, drag, zoom, reset, capture exclusion and dismissal.
- `--security` checks privacy defaults on settings errors, exclusive file creation and refusal to export replaced screenshots, videos or marked frames. It uses disposable files in a separate test profile.
- The optional `--mic` check records about three seconds from the default microphone, checks the AAC stream, reports its peak and deletes the clip. A zero peak means no detected signal.
- The separate `--gallery` command refreshes the README screenshots using the WPF controls, sample app names, a demo wallpaper and real recording frames. Use a 1920 × 1080 or larger primary display and inspect every image before committing.
- Settings live in `%LOCALAPPDATA%\Quishot`. Set `QUISHOT_HOME` for an isolated configuration. The `--tray` launch flag keeps the capture bar hidden. The optional startup entry is scoped to the signed-in Windows account.
- Quit from the tray before upgrading or uninstalling. Uninstalling removes the shortcuts and startup entry and keeps the user's captures and preferences.

## Security and privacy

Download the installer and `SHA256SUMS.txt` from the [same GitHub release](https://github.com/thefallofdev/quishot/releases/latest). In that folder, compare the output below with the line for `QuishotSetup.exe` before running it. Stop if they differ. The checksum checks the downloaded bytes. The installer has no publisher signature.

```powershell
(Get-FileHash .\QuishotSetup.exe -Algorithm SHA256).Hash
```

- Quishot runs under your Windows account. Use a folder you control. Captures, timestamps and exports are ordinary unencrypted files. Other apps with access to the same folder or clipboard can read them. Quitting releases Quishot’s in-memory screenshots and pins. It leaves saved files, the Windows clipboard and its history alone.
- Enable Privacy mode **before** capturing sensitive material. Check every cover before confirming. Editing later cannot recall earlier copies. Review videos, marked frames and audio separately. If an existing settings file is unreadable or invalid, Quishot starts with review on, screenshot saving off and the microphone off. Removing the settings file restores first-run defaults.
- **For agent** includes local paths, which can reveal your Windows username. ZIP exports use relative names. Quishot checks file identity, size and last write time before exporting each item. This detects common changes and replacements without hashing large recordings. Inspect the contents yourself before sharing.
- For a dependency check, run `dotnet restore tests -p:Platform=x64 -p:NuGetAuditMode=all` followed by `dotnet package list --project Quishot --include-transitive --vulnerable`. Also run the security and packaged checks above before releasing a new installer.

## In-app update checks

The Windows source build checks GitHub for a newer stable `vX.Y.Z` release with an uploaded `QuishotSetup.exe`. Published v0.6.0 has no update checker. After installing a build with this change, users can choose **Settings → Check for updates** or wait for the daily background check. To disable background requests, turn off **Settings > General > Check for updates automatically**. Manual checks remain available. A new version adds a **View release** link to the capture panel. The app does not download or run the installer. Quit Quishot before upgrading.

Keep the installer version in sync with the tag. The [preview update notes](avalonia.md#updates) describe the shared request, cache and preview ZIP names.

## Automated release checks

The [Windows workflow](../.github/workflows/security.yml) runs on pull requests to main, pushes to main, version tags, a weekly schedule and manual runs. It audits transitive NuGet packages, builds with .NET security analyzers, runs `--security` and checks the version and executable inside the installer. The interactive checks above still need a Windows desktop.

Before publishing, wait for CodeQL and the Windows workflow to pass on the release commit. Push a tag matching the installer version. Download the **Quishot-Windows-x64** artifact from the successful tag run and verify the installer before attaching it to the release. Use the real tag in place of `vX.Y.Z`.

```powershell
gh attestation verify QuishotSetup.exe -R thefallofdev/quishot --signer-workflow thefallofdev/quishot/.github/workflows/security.yml --source-ref refs/tags/vX.Y.Z --deny-self-hosted-runners
```

## Code signing policy

Public releases through v0.6.0 have checksums only. New GitHub Actions builds on main and version tags also receive a GitHub attestation. It ties the exact installer to a workflow and commit. It does not supply a Windows publisher signature.

Quishot does not yet have a Windows publisher certificate. The packager gives the app and installer the same product name and version, including the source commit. For a signed release, sign and verify the app first, package that file, then sign and verify the installer. Generate checksums and attestations from the final bytes. Never reuse a previous build’s attestation.

For local Authenticode signing, set `QUISHOT_SIGNING_THUMBPRINT` to the certificate thumbprint in the Windows user certificate store. Set `SIGNTOOL` to the Windows SDK SignTool path if it is not on PATH. Run `python tools/package.py --installer --sign`. The command requires an explicit certificate, timestamps both signatures and verifies them. It stops on signing or verification failure. The current hosted build has no publisher certificate. For release files, follow the [checksum and immutable release steps](avalonia.md#release-verification) after signing.

## Local diagnostics

Quishot keeps the current and previous session in `%LOCALAPPDATA%\Quishot\session.log` and `session.previous.log`. It records startup, quit requests, Windows session endings, completed exits and unhandled exception types with Quishot method names. It omits exception messages, capture data, clipboard contents and window titles. A missing exit entry means shutdown did not finish logging. It cannot identify the cause of an external termination.

## Resource use

Quishot includes the .NET desktop runtime. The installer is about 79 MiB. Allow another 180 MiB for files unpacked on first launch. Windows OCR runs only when you choose **Copy text**.

These are short local tests of the v0.3.0 recorder on Windows 11 with a Ryzen 7 9800X3D and an RTX 5070 Ti. Each row shows the median of three runs. A separate app animated a 1280 × 720 window. The recorder encoded H.264 at 30 fps without audio. Measurements cover five seconds after warmup and exclude the source app.

| Recording options | Output | CPU across all cores | RAM in use | Dedicated GPU memory |
| --- | --- | ---: | ---: | ---: |
| Default | 1280 × 720 | 0.83% | 149 MiB | 127 MiB |
| Smooth pointer | 1280 × 720 | 0.77% | 150 MiB | 130 MiB |
| Demo background | 1460 × 900 | 0.79% | 181 MiB | 369 MiB |
| Both | 1460 × 900 | 0.79% | 181 MiB | 371 MiB |

RAM shows the recording process's working set. Small CPU differences varied between runs. The background adds pixels and can increase video size considerably. Leave it off for compact clips. Results depend on hardware, resolution and content.
