# Quishot

## Keep Windows and macOS in sync

- Implement every user-facing feature, behavior change and bug fix in both shipping apps in the same change. The Windows installer ships the WPF app in `Quishot`. The macOS app uses `Quishot.Desktop`. Testing the Avalonia preview on Windows alone does not cover either native release.
- Check the equivalent flow on both platforms, including how it starts and ends, defaults, saved preferences, shortcuts and feedback. Keep the result consistent while respecting native controls and OS conventions. Reuse `Quishot.Core` for shared behavior when practical.
- Closing Settings or Preferences restores the capture bar only if it was visible before the user opened the menu or dialog. Test both starting states.
- If a request explicitly targets one OS or an issue is platform-specific, verify the other app already has the intended behavior. Explain any remaining difference and its reason.
- Add or update regression checks for both apps. Report what was tested on each OS, including any native checks still outstanding.

## Build and verify

- Shared tests run with `dotnet run --project Quishot.Core.Tests -c Release`.
- On Windows, run `dotnet build tests -c Release -p:Platform=x64 -warnaserror` and the relevant checks in [the Windows guide](docs/development.md). Build the installer with `python tools/package.py --installer`.
- For macOS, follow [the desktop guide](docs/avalonia.md). Run the relevant checks on a Mac, including `--check-shell` for menu, shortcut or preferences changes.
