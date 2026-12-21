"""Publish the Windows x64 executable with its third-party notices."""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

# Optional Authenticode signing. Never substitute a different certificate or
# silently fall back to unsigned files when signing was requested.
signer = os.environ.get("QUISHOT_SIGNING_THUMBPRINT", "").strip()
if "--sign" in sys.argv and not re.fullmatch(r"[a-fA-F0-9]{40}", signer):
    raise SystemExit("Set QUISHOT_SIGNING_THUMBPRINT to a Windows code signing certificate thumbprint.")


def sign(path):
    tool = os.environ.get("SIGNTOOL", "signtool.exe")
    subprocess.run([tool, "sign", "/sha1", signer, "/fd", "SHA256", "/tr",
                    "http://timestamp.digicert.com", "/td", "SHA256", str(path)], check=True)
    subprocess.run([tool, "verify", "/pa", "/all", "/tw", str(path)], check=True)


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
shutil.copyfile(root / "assets" / "fonts" / "Inter-LICENSE.txt", notices / "Inter.txt")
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
if "--sign" in sys.argv:
    sign(output / "Quishot.exe")
print(output / "Quishot.exe")
if "--installer" in sys.argv:
    # SignPath checks the product version on both files. Read the actual
    # published metadata so a repack cannot silently omit the commit suffix.
    powershell = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    version = subprocess.check_output(
        [str(powershell), "-NoProfile", "-NonInteractive", "-Command",
         "(Get-Item -LiteralPath 'Quishot.exe').VersionInfo.ProductVersion"],
        cwd=output, text=True).strip()
    match = re.fullmatch(r"([0-9]+\.[0-9]+\.[0-9]+)(?:\+[a-fA-F0-9]{40})?", version)
    if not match:
        raise ValueError("Unexpected Quishot product version")
    compiler = os.environ.get("MAKENSIS") or shutil.which("makensis") or str(
        Path(os.environ["ProgramFiles(x86)"]) / "NSIS" / "makensis.exe")
    subprocess.run([compiler, "/V2", f"/DAPP_VERSION={match[1]}", f"/DPRODUCT_VERSION={version}",
                    str(root / "tools" / "setup.nsi")], check=True)
    installer = root / "artifacts" / "QuishotSetup.exe"
    if "--sign" in sys.argv:
        sign(installer)
    print(installer)
