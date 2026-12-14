# Build and test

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
dotnet run --project tests -c Release -p:Platform=x64 -- --sources
dotnet run --project tests -c Release -p:Platform=x64 -- --capture
dotnet run --project tests -c Release -p:Platform=x64 -- --package
dotnet run --project tests -c Release -p:Platform=x64 -- --package-demo
dotnet run --project tests -c Release -p:Platform=x64 -- --workflows
dotnet run --project tests -c Release -p:Platform=x64 -- --region-lifetime
dotnet run --project tests -c Release -p:Platform=x64 -- --app-picker
dotnet run --project tests -c Release -p:Platform=x64 -- --popup
dotnet run --project tests -c Release -p:Platform=x64 -- --pins
```

- The `--ocr` and `--package` checks use the English Windows OCR language pack and compare actual recognized text. The app uses your Windows language preferences and falls back to an installed recognizer.
- `--contrast` checks flattened annotations and decodes the recorded ring in a light/dark transition. `--demo` checks window isolation, framing and motion. `--package-demo` toggles both effects, drives the mouse along two curves and tracks the arrow in the encoded video.
- `--workflows` exercises review and cancel, OCR after redaction, repeat capture, screenshot ZIPs, optional shortcuts and overlapping windows. `--package` also verifies the contents of full and frames-only ZIPs.
- `--region-lifetime` captures a 1216 × 687 test pattern with editing off. It checks the saved and copied pixels, automatic dismissal, Windows tray registration, repeated hotkeys and reopening the original capture bar. Use a primary work area of at least 1320 × 780.
- `--app-picker` checks hover selection, Tab access to a covered window, recording, the disabled setting and a clean exit through Settings.
- `--popup` checks the Settings row, microphone selector focus, one-off edits, cancellation, and clipboard-only screenshots with automatic editing and privacy review.
- `--pins` reopens a screenshot after the popup expires, verifies edited pixels and file handling, and exercises pinning, drag, zoom, reset, capture exclusion and dismissal.
- The optional `--mic` check records about three seconds from the default microphone, checks the AAC stream, reports its peak and deletes the clip. A zero peak means no detected signal.
- The separate `--gallery` command refreshes the README screenshots using the WPF controls, sample app names, a demo wallpaper and real recording frames. Use a 1920 × 1080 or larger primary display and inspect every image before committing.
- Settings live in `%LOCALAPPDATA%\Quishot`. Set `QUISHOT_HOME` for an isolated configuration. The `--tray` launch flag keeps the capture bar hidden. The optional startup entry is scoped to the signed-in Windows account.
- Quit from the tray before upgrading or uninstalling. Uninstalling removes the shortcuts and startup entry and keeps the user's captures and preferences.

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
