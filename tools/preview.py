"""Build the local Avalonia preview without touching the production installer."""
import argparse
import json
from pathlib import Path
import platform
import plistlib
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--apple-development", action="store_true",
                    help="Sign with the Mac's existing Apple Development identity for local tests")
options = parser.parse_args()
mac = sys.platform == "darwin"
if options.apple_development and not mac:
    parser.error("--apple-development requires macOS")
if (mac and platform.machine() != "arm64") or (not mac and sys.platform != "win32"):
    raise SystemExit("Build on Apple silicon or Windows x64.")
artifacts = root / "artifacts"
artifacts.mkdir(exist_ok=True)
version = ET.parse(root / "Quishot.Desktop/Quishot.Desktop.csproj").findtext("PropertyGroup/Version")
short_version = version.split("-")[0]
rid = "osx-arm64" if mac else "win-x64"
target = artifacts / ("Quishot.app" if mac else "Quishot-Preview")
archive = artifacts / ("Quishot-macOS-arm64.zip" if mac else "Quishot-Preview-win-x64.zip")


def run(*args):
    subprocess.run(args, check=True, cwd=root)


with tempfile.TemporaryDirectory(dir=artifacts) as stage:
    package = Path(stage) / target.name
    binaries = package / "Contents" / "MacOS" if mac else package
    run("dotnet", "publish", "Quishot.Desktop", "-c", "Release", "-r", rid, "--self-contained",
        "-p:DebugType=None", "-warnaserror", "-o", binaries)
    assets = json.loads((root / "Quishot.Desktop/obj/project.assets.json").read_text(encoding="utf-8-sig"))
    notices = (package / "Contents" / "Resources" if mac else package) / "Notices"
    notices.mkdir(parents=True)
    shutil.copyfile(root / "LICENSE", notices / "Quishot.txt")
    shutil.copyfile(root / "assets" / "fonts" / "Inter-LICENSE.txt", notices / "Inter.txt")
    runtime = "microsoft.netcore.app.runtime." + rid
    version = next(d["version"].strip("[]").split(",")[0] for f in assets["project"]["frameworks"].values()
                   for d in f.get("downloadDependencies", []) if d["name"].lower() == runtime)
    runtime_dir = next(Path(p) / runtime / version for p in assets["packageFolders"]
                       if (Path(p) / runtime / version).is_dir())
    shutil.copyfile(runtime_dir / "LICENSE.TXT", notices / "DotNet.txt")
    shutil.copyfile(runtime_dir / "THIRD-PARTY-NOTICES.TXT", notices / "DotNet-Third-Party.txt")
    staged_archive = Path(stage) / archive.name
    if mac:
        contents = package / "Contents"
        resources = contents / "Resources"
        shutil.copyfile(root / "assets/quishot-mark.png", resources / "MenuMark.png")
        icons = Path(stage) / "Quishot.iconset"
        icons.mkdir()
        for points in (16, 32, 128, 256, 512):
            for scale in (1, 2):
                if points * scale > 512:
                    continue
                suffix = "@2x" if scale == 2 else ""
                icon = icons / f"icon_{points}x{points}{suffix}.png"
                run("sips", "-Z", str(points * scale), "assets/quishot-mark.png", "--out", icon)
        run("iconutil", "-c", "icns", icons, "-o", resources / "Quishot.icns")
        with (contents / "Info.plist").open("wb") as f:
            plistlib.dump(dict(
                CFBundleExecutable="Quishot.Desktop", CFBundleIdentifier="com.thefallofdev.quishot",
                CFBundleName="Quishot", CFBundleDisplayName="Quishot", CFBundlePackageType="APPL", CFBundleIconFile="Quishot.icns",
                CFBundleVersion=short_version, CFBundleShortVersionString=short_version, LSMinimumSystemVersion="14.0",
                NSHighResolutionCapable=True,
                NSScreenCaptureUsageDescription="Capture a screenshot or record a selected window, region or screen.",
                NSMicrophoneUsageDescription="Record your narration when you turn on the microphone in Quishot.",
            ), f)
        identity = "Apple Development" if options.apple_development else "-"
        # Local, self-contained build. The runtime places managed DLLs and
        # native libraries together under Contents/MacOS.
        run("codesign", "--force", "--deep", "--timestamp=none", "--sign", identity, package)
        run("codesign", "--verify", "--deep", "--strict", package)
        run("ditto", "-c", "-k", "--sequesterRsrc", "--keepParent", package, staged_archive)
        unpacked = Path(stage) / "unpacked"
        run("ditto", "-x", "-k", staged_archive, unpacked)
        run("codesign", "--verify", "--deep", "--strict", unpacked / package.name)
    else:
        for suffix in ("pdb", "xml"):
            (binaries / ("ScreenRecorderLib." + suffix)).unlink(missing_ok=True)
        recorder = next(v["path"] for k, v in assets["libraries"].items() if k.startswith("ScreenRecorderLib/"))
        license_file = next(Path(p) / recorder / "LICENSE" for p in assets["packageFolders"]
                            if (Path(p) / recorder / "LICENSE").exists())
        shutil.copyfile(license_file, notices / "ScreenRecorderLib.txt")
        shutil.make_archive(str(staged_archive.with_suffix("")), "zip", stage, package.name)
    # Replace only our own generated preview, after a successful publish.
    if target.exists():
        target.rename(Path(stage) / "previous")
    package.rename(target)
    staged_archive.replace(archive)
print(target if mac else target / "Quishot.Desktop.exe")
print(archive)
