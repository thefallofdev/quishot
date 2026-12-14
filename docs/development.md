# Build and test

Use 64-bit Windows 11 with Media Foundation, the Visual C++ x64 runtime, the .NET 10 SDK and Python 3. Install NSIS 3 to build the installer. The packager looks for `makensis` on PATH or in its usual Program Files folder, and accepts a `MAKENSIS` override.

```powershell
dotnet build tests -c Release -p:Platform=x64 -warnaserror
py tools/package.py --installer
```

The output is `artifacts\QuishotSetup.exe`. Omit `--installer` to produce only the portable folder under `artifacts\Quishot`. Keep its third-party notices beside the executable. The self-contained build includes .NET. Recording uses Windows Graphics Capture, Media Foundation and [ScreenRecorderLib](https://github.com/sskodje/ScreenRecorderLib).

## Local checks

Quit Quishot first. Use an unlocked desktop at 100% scaling with FFprobe on PATH. These interactive checks briefly cover a display and move the pointer. The packaged test sends real input and uses the clipboard. Save important clipboard contents first. Test files stay under `artifacts`.

```powershell
dotnet run --project tests -c Release -p:Platform=x64 -- --ui
dotnet run --project tests -c Release -p:Platform=x64 -- --ocr
dotnet run --project tests -c Release -p:Platform=x64 -- --sources
dotnet run --project tests -c Release -p:Platform=x64 -- --capture
dotnet run --project tests -c Release -p:Platform=x64 -- --package
```

- The `--ocr` and `--package` checks use the English Windows OCR language pack and compare actual recognized text. The app uses your Windows language preferences and falls back to an installed recognizer.
- The optional `--mic` check records about three seconds from the default microphone, checks the AAC stream, reports its peak and deletes the clip. A zero peak means no detected signal.
- The separate `--gallery` command refreshes the README screenshots using the WPF controls, sample app names, a demo wallpaper and a real recording frame. Use a 2560 × 1440 primary display and inspect every image before committing.
- Settings live in `%LOCALAPPDATA%\Quishot`. Set `QUISHOT_HOME` for an isolated configuration. The `--tray` launch flag keeps the capture bar hidden. The optional startup entry is scoped to the signed-in Windows account.
- Quit from the tray before upgrading or uninstalling. Uninstalling removes the shortcuts and startup entry and keeps the user's captures and preferences.
