"""Publish the Windows x64 executable with its third-party notices."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
project = root / "Quishot"
output = root / "artifacts" / "Quishot"
dotnet = os.environ.get("DOTNET_EXE", "dotnet")
subprocess.run([dotnet, "publish", str(project), "-p:Platform=x64", "-c", "Release",
                "-r", "win-x64", "--self-contained", "-p:PublishSingleFile=true",
                "-o", str(output)], check=True)
assets = json.loads((project / "obj" / "project.assets.json").read_text(encoding="utf-8-sig"))
packages = [Path(p) for p in assets["packageFolders"]]
runtime = assets["project"]["frameworks"]
version = next(dep["version"].strip("[]").split(",")[0]
               for framework in runtime.values()
               for dep in framework.get("downloadDependencies", [])
               if dep["name"].lower() == "microsoft.netcore.app.runtime.win-x64")
recorder = next(k.split("/")[1] for k in assets["libraries"] if k.startswith("ScreenRecorderLib/"))
notices = output / "Notices"
notices.mkdir(exist_ok=True)
for package, release, name, target in [
    ("screenrecorderlib", recorder, "LICENSE", "ScreenRecorderLib.txt"),
    ("microsoft.netcore.app.runtime.win-x64", version, "LICENSE.TXT", "DotNet.txt"),
    ("microsoft.netcore.app.runtime.win-x64", version, "THIRD-PARTY-NOTICES.TXT", "DotNet-Third-Party.txt"),
    ("microsoft.windowsdesktop.app.runtime.win-x64", version, "LICENSE", "WindowsDesktop.txt"),
]:
    rel = Path(package) / release / name
    src = next(base / rel for base in packages if (base / rel).exists())
    shutil.copyfile(src, notices / target)
for file in ("ScreenRecorderLib.pdb", "ScreenRecorderLib.xml"):
    (output / file).unlink(missing_ok=True)
print(output / "Quishot.exe")
if "--installer" in sys.argv:
    compiler = os.environ.get("MAKENSIS") or shutil.which("makensis") or str(
        Path(os.environ["ProgramFiles(x86)"]) / "NSIS" / "makensis.exe")
    subprocess.run([compiler, "/V2", str(root / "tools" / "setup.nsi")], check=True)
    print(root / "artifacts" / "QuishotSetup.exe")
