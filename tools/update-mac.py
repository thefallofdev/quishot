#!/usr/bin/env python3
"""Update Quishot on Apple silicon macOS from GitHub Actions, a Release, a local ZIP, or a local build."""
from __future__ import annotations

import argparse
import hashlib
import hmac
import json
import os
from pathlib import Path
import platform
import plistlib
import re
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

DEFAULT_REPO = "thefallofdev/quishot"
WORKFLOW_FILE = "preview.yml"
ARTIFACT_NAME = "preview-macos-15"
ARCHIVE_NAME = "Quishot-macOS-arm64.zip"
MANIFEST_NAME = "SHA256SUMS.txt"
APP_NAME = "Quishot.app"
BUNDLE_ID = "com.thefallofdev.quishot"
EXECUTABLE_NAME = "Quishot.Desktop"
MANIFEST_LINE = re.compile(r"^([0-9a-f]{64})  ([^\r\n/\\]+)$")
USER_AGENT = "quishot-update-mac"


class UpdateError(RuntimeError):
    """User-facing updater failure with an actionable message."""


def sha256_file(path: Path) -> str:
    if path.is_symlink() or not path.is_file():
        raise UpdateError(f"Expected a regular file: {path}")
    if path.stat().st_size == 0:
        raise UpdateError(f"File is empty: {path}")
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def parse_manifest(manifest_path: Path) -> dict[str, str]:
    if manifest_path.is_symlink() or not manifest_path.is_file():
        raise UpdateError(f"Refusing invalid or linked checksum manifest: {manifest_path}")
    text = manifest_path.read_text(encoding="utf-8")
    entries: dict[str, str] = {}
    for line_no, raw in enumerate(text.splitlines(), start=1):
        if not raw:
            continue
        match = MANIFEST_LINE.match(raw)
        if not match:
            raise UpdateError(f"Invalid line {line_no} in {manifest_path.name}")
        digest, name = match.groups()
        if name in entries:
            raise UpdateError(f"Duplicate entry for {name} in {manifest_path.name}")
        entries[name] = digest
    if not entries:
        raise UpdateError(f"Checksum manifest is empty: {manifest_path}")
    return entries


def verify_checksum(archive_path: Path, manifest_path: Path) -> str:
    entries = parse_manifest(manifest_path)
    expected = entries.get(archive_path.name)
    if expected is None:
        raise UpdateError(f"{archive_path.name} is missing from {manifest_path.name}")
    actual = sha256_file(archive_path)
    if not hmac.compare_digest(actual, expected):
        raise UpdateError(
            f"SHA-256 mismatch for {archive_path.name}.\n"
            f"  Expected: {expected}\n"
            f"  Actual:   {actual}"
        )
    return actual


def github_headers(token: str | None = None, accept: str = "application/vnd.github+json") -> dict[str, str]:
    headers = {
        "Accept": accept,
        "User-Agent": USER_AGENT,
        "X-GitHub-Api-Version": "2022-11-28",
    }
    if token:
        headers["Authorization"] = f"Bearer {token}"
    return headers


class SafeRedirectHandler(urllib.request.HTTPRedirectHandler):
    """Enforce HTTPS on redirects and drop Authorization when crossing hosts."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if not newurl.startswith("https://"):
            raise UpdateError(f"Refusing non-HTTPS redirect URL: {newurl}")
        redirected = super().redirect_request(req, fp, code, msg, headers, newurl)
        if redirected is None:
            return None
        old_host = urllib.parse.urlparse(req.full_url).netloc.lower()
        new_host = urllib.parse.urlparse(newurl).netloc.lower()
        if old_host != new_host:
            for hdrs in (redirected.headers, redirected.unredirected_hdrs):
                for key in [k for k in hdrs if k.lower() == "authorization"]:
                    del hdrs[key]
        return redirected


_HTTP_OPENER = urllib.request.build_opener(SafeRedirectHandler())


def http_get_json(url: str, token: str | None = None):
    if not url.startswith("https://"):
        raise UpdateError(f"Refusing non-HTTPS URL: {url}")
    request = urllib.request.Request(url, headers=github_headers(token))
    try:
        with _HTTP_OPENER.open(request, timeout=30) as response:
            return json.loads(response.read().decode("utf-8"))
    except urllib.error.HTTPError as exc:
        body = exc.read().decode("utf-8", errors="replace").strip()
        raise UpdateError(f"GitHub request failed ({exc.code}) for {url}: {body or exc.reason}") from exc
    except urllib.error.URLError as exc:
        raise UpdateError(f"Network error contacting GitHub: {exc.reason}") from exc


def http_download(url: str, dest: Path, token: str | None = None, accept: str = "application/octet-stream") -> None:
    if not url.startswith("https://"):
        raise UpdateError(f"Refusing non-HTTPS download URL: {url}")
    request = urllib.request.Request(url, headers=github_headers(token, accept=accept))
    try:
        with _HTTP_OPENER.open(request, timeout=120) as response, dest.open("wb") as out:
            shutil.copyfileobj(response, out, length=1024 * 1024)
    except urllib.error.HTTPError as exc:
        raise UpdateError(f"Download failed ({exc.code}) for {url}: {exc.reason}") from exc
    except urllib.error.URLError as exc:
        raise UpdateError(f"Network error downloading {url}: {exc.reason}") from exc


def safe_unpack_artifact_envelope(envelope_zip: Path, dest_dir: Path) -> tuple[Path, Path]:
    """Safely extract GitHub Actions' outer artifact zip containing Quishot-macOS-arm64.zip + SHA256SUMS.txt."""
    if envelope_zip.is_symlink() or not envelope_zip.is_file():
        raise UpdateError(f"Invalid archive path: {envelope_zip}")
    root = dest_dir.resolve()
    with zipfile.ZipFile(envelope_zip, "r") as zf:
        for info in zf.infolist():
            mode = info.external_attr >> 16
            if (mode & 0o170000) == 0o120000:
                raise UpdateError(f"Refusing symlink inside artifact zip: {info.filename}")
            if info.is_dir():
                continue
            target = (root / info.filename).resolve()
            try:
                target.relative_to(root)
            except ValueError as exc:
                raise UpdateError(f"Refusing unsafe path inside artifact zip: {info.filename}") from exc
            if target.name not in (ARCHIVE_NAME, MANIFEST_NAME):
                continue
            target.parent.mkdir(parents=True, exist_ok=True)
            with zf.open(info, "r") as src, target.open("wb") as out:
                shutil.copyfileobj(src, out, length=1024 * 1024)
    archive = dest_dir / ARCHIVE_NAME
    manifest = dest_dir / MANIFEST_NAME
    if not archive.is_file() or not manifest.is_file():
        raise UpdateError(
            f"{envelope_zip.name} does not contain both {ARCHIVE_NAME} and {MANIFEST_NAME}."
        )
    return archive, manifest


def select_release_assets(releases: list[dict], include_prerelease: bool) -> tuple[str, str, str]:
    """Return (tag_name, archive_url, manifest_url) from GitHub release entries."""
    for rel in releases:
        if rel.get("draft"):
            continue
        if rel.get("prerelease") and not include_prerelease:
            continue
        assets = {a.get("name"): a.get("browser_download_url") for a in rel.get("assets", [])}
        archive_url = assets.get(ARCHIVE_NAME)
        manifest_url = assets.get(MANIFEST_NAME)
        if archive_url and manifest_url:
            return str(rel.get("tag_name") or ""), str(archive_url), str(manifest_url)
    hint = "Try --prerelease or --main for the latest build from main." if not include_prerelease else "Try --main for the latest CI build."
    raise UpdateError(f"No matching GitHub release with {ARCHIVE_NAME} and {MANIFEST_NAME} was found. {hint}")


def download_from_main(repo: str, run_id: str | None, work_dir: Path) -> tuple[Path, Path, str]:
    gh = shutil.which("gh")
    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")

    if gh:
        auth = subprocess.run([gh, "auth", "status"], capture_output=True, text=True)
        if auth.returncode == 0:
            if not run_id:
                listed = subprocess.run(
                    [
                        gh, "run", "list",
                        "--repo", repo,
                        "--workflow", WORKFLOW_FILE,
                        "--branch", "main",
                        "--status", "success",
                        "--limit", "10",
                        "--json", "databaseId,headSha,displayTitle,createdAt",
                    ],
                    capture_output=True,
                    text=True,
                )
                if listed.returncode != 0:
                    raise UpdateError(f"Failed to query GitHub Actions runs:\n{listed.stderr.strip()}")
                runs = json.loads(listed.stdout or "[]")
                if not runs:
                    raise UpdateError(f"No successful {WORKFLOW_FILE} runs found on main for {repo}.")
                chosen = runs[0]
                run_id = str(chosen["databaseId"])
                label = f"main CI run #{run_id} ({str(chosen.get('headSha', ''))[:7]})"
            else:
                label = f"CI run #{run_id}"

            print(f"Downloading {ARTIFACT_NAME} from {label}...")
            dl = subprocess.run(
                [
                    gh, "run", "download", str(run_id),
                    "--repo", repo,
                    "--name", ARTIFACT_NAME,
                    "--dir", str(work_dir),
                ],
                capture_output=True,
                text=True,
            )
            if dl.returncode != 0:
                raise UpdateError(
                    f"Could not download artifact {ARTIFACT_NAME} from run {run_id}:\n{dl.stderr.strip()}"
                )
            archive = work_dir / ARCHIVE_NAME
            manifest = work_dir / MANIFEST_NAME
            if not archive.is_file() or not manifest.is_file():
                raise UpdateError(f"Downloaded artifact is missing {ARCHIVE_NAME} or {MANIFEST_NAME}.")
            return archive, manifest, label

    if token:
        if not run_id:
            runs_data = http_get_json(
                f"https://api.github.com/repos/{repo}/actions/workflows/{WORKFLOW_FILE}/runs"
                "?branch=main&status=success&per_page=5",
                token=token,
            )
            runs = runs_data.get("workflow_runs") or []
            if not runs:
                raise UpdateError(f"No successful {WORKFLOW_FILE} runs found on main for {repo}.")
            run_id = str(runs[0]["id"])
            label = f"main CI run #{run_id} ({str(runs[0].get('head_sha', ''))[:7]})"
        else:
            label = f"CI run #{run_id}"

        artifacts_data = http_get_json(
            f"https://api.github.com/repos/{repo}/actions/runs/{run_id}/artifacts?per_page=20",
            token=token,
        )
        artifact = next(
            (a for a in artifacts_data.get("artifacts", []) if a.get("name") == ARTIFACT_NAME and not a.get("expired")),
            None,
        )
        if not artifact:
            raise UpdateError(f"Artifact {ARTIFACT_NAME} not found (or expired) on run #{run_id}.")
        envelope = work_dir / f"{ARTIFACT_NAME}.zip"
        print(f"Downloading {ARTIFACT_NAME} from {label}...")
        http_download(artifact["archive_download_url"], envelope, token=token)
        archive, manifest = safe_unpack_artifact_envelope(envelope, work_dir / "unpacked")
        return archive, manifest, label

    raise UpdateError(
        "GitHub requires authentication to download Actions build artifacts.\n"
        "Pick whichever is easiest:\n"
        "  1. Install and sign in with GitHub CLI:\n"
        "       brew install gh && gh auth login\n"
        "     Then re-run this command.\n"
        "  2. Or download 'preview-macos-15' from GitHub Actions in your browser:\n"
        f"       https://github.com/{repo}/actions/workflows/{WORKFLOW_FILE}\n"
        "     Then run:\n"
        "       python3 tools/update-mac.py --zip ~/Downloads/preview-macos-15.zip\n"
        "  3. Or build directly from a local git clone:\n"
        "       python3 tools/update-mac.py --local"
    )


def download_from_release(repo: str, tag: str | None, include_prerelease: bool, work_dir: Path) -> tuple[Path, Path, str]:
    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
    if tag:
        rel = http_get_json(f"https://api.github.com/repos/{repo}/releases/tags/{tag}", token=token)
        tag_name, archive_url, manifest_url = select_release_assets([rel], include_prerelease=True)
    else:
        releases = http_get_json(f"https://api.github.com/repos/{repo}/releases?per_page=30", token=token)
        tag_name, archive_url, manifest_url = select_release_assets(releases, include_prerelease=include_prerelease)

    archive = work_dir / ARCHIVE_NAME
    manifest = work_dir / MANIFEST_NAME
    print(f"Downloading release {tag_name}...")
    http_download(manifest_url, manifest, token=token)
    http_download(archive_url, archive, token=token)
    return archive, manifest, f"release {tag_name}"


def prepare_local_zip(zip_path: Path, manifest_override: Path | None, work_dir: Path) -> tuple[Path, Path | None, str]:
    resolved = zip_path.expanduser().resolve()
    if resolved.is_symlink() or not resolved.is_file():
        raise UpdateError(f"ZIP file not found: {resolved}")
    with zipfile.ZipFile(resolved, "r") as zf:
        names = {Path(name).name for name in zf.namelist()}
    if ARCHIVE_NAME in names and MANIFEST_NAME in names:
        archive, manifest = safe_unpack_artifact_envelope(resolved, work_dir / "envelope")
        if manifest_override is not None:
            override = manifest_override.expanduser().resolve()
            if not override.is_file():
                raise UpdateError(f"Manifest not found: {override}")
            manifest = override
        return archive, manifest, f"local artifact {resolved.name}"

    manifest = manifest_override.expanduser().resolve() if manifest_override else resolved.with_name(MANIFEST_NAME)
    if not manifest.is_file():
        if manifest_override:
            raise UpdateError(f"Manifest not found: {manifest}")
        manifest = None
    return resolved, manifest, f"local zip {resolved.name}"


def build_local_app(apple_development: bool) -> Path:
    candidates = [Path.cwd()]
    if "__file__" in globals():
        script_path = Path(__file__)
        if script_path.is_file():
            candidates.insert(0, script_path.resolve().parents[1])
    repo_root = next((c for c in candidates if (c / "tools" / "preview.py").is_file()), None)
    if repo_root is None:
        raise UpdateError("Could not locate tools/preview.py. Run --local from inside a Quishot git clone.")

    cmd = [sys.executable, str(repo_root / "tools" / "preview.py")]
    if apple_development:
        cmd.append("--apple-development")
    print("Building Quishot locally via tools/preview.py...")
    subprocess.run(cmd, check=True, cwd=repo_root)
    built = repo_root / "artifacts" / APP_NAME
    if not built.is_dir():
        raise UpdateError(f"Expected built app bundle at {built}")
    return built


def resolve_install_dest(system_apps: Path, user_apps: Path, can_write) -> Path:
    system_target = system_apps / APP_NAME
    if system_target.exists() or system_target.is_symlink():
        if system_apps.is_dir() and can_write(system_apps) and can_write(system_target):
            return system_target
        raise UpdateError(
            f"An existing {system_target} is installed, but this user cannot write to {system_apps}.\n"
            f"Refusing to install a second copy in {user_apps / APP_NAME} (two copies confuse Spotlight "
            "and macOS Screen Recording permissions).\n"
            "Fix by running the updater with sudo, or remove the old app in Finder first, or pass "
            f"--dest {user_apps / APP_NAME} explicitly."
        )
    if system_apps.is_dir() and can_write(system_apps):
        return system_target
    return user_apps / APP_NAME


def default_install_dest() -> Path:
    return resolve_install_dest(Path("/Applications"), Path.home() / "Applications", lambda p: os.access(p, os.W_OK))


def quit_running_app() -> None:
    if subprocess.run(["pgrep", "-x", EXECUTABLE_NAME], capture_output=True).returncode != 0:
        return
    subprocess.run(
        ["osascript", "-e", f'tell application id "{BUNDLE_ID}" to quit'],
        capture_output=True,
        text=True,
    )
    deadline = time.monotonic() + 4.0
    while time.monotonic() < deadline:
        check = subprocess.run(["pgrep", "-x", EXECUTABLE_NAME], capture_output=True)
        if check.returncode != 0:
            return
        time.sleep(0.2)
    subprocess.run(["pkill", "-TERM", "-x", EXECUTABLE_NAME], capture_output=True)
    deadline = time.monotonic() + 2.0
    while time.monotonic() < deadline:
        check = subprocess.run(["pgrep", "-x", EXECUTABLE_NAME], capture_output=True)
        if check.returncode != 0:
            return
        time.sleep(0.2)
    raise UpdateError("Quishot is still running. Stop any active recording, quit Quishot, and retry.")


def verify_app_bundle(app_bundle: Path, check_codesign: bool = True) -> dict:
    if app_bundle.is_symlink() or not app_bundle.is_dir():
        raise UpdateError(f"Invalid app bundle: {app_bundle}")
    executable = app_bundle / "Contents" / "MacOS" / EXECUTABLE_NAME
    plist_path = app_bundle / "Contents" / "Info.plist"
    if not executable.is_file() or not plist_path.is_file():
        raise UpdateError(f"{app_bundle} is missing expected bundle contents.")
    with plist_path.open("rb") as f:
        info = plistlib.load(f)
    if info.get("CFBundleIdentifier") != BUNDLE_ID:
        raise UpdateError(f"Unexpected bundle identifier: {info.get('CFBundleIdentifier')!r}")
    if check_codesign:
        verify = subprocess.run(
            ["codesign", "--verify", "--deep", "--strict", str(app_bundle)],
            capture_output=True,
            text=True,
        )
        if verify.returncode != 0:
            raise UpdateError(f"Code signature verification failed:\n{verify.stderr.strip()}")
    return info


def extract_app_on_macos(archive_path: Path, stage_dir: Path) -> Path:
    subprocess.run(["ditto", "-x", "-k", str(archive_path), str(stage_dir)], check=True)
    extracted = stage_dir / APP_NAME
    if not extracted.is_dir():
        raise UpdateError(f"Archive {archive_path.name} did not contain {APP_NAME}.")
    return extracted


def install_app_bundle(
    source_app: Path,
    dest_app: Path,
    *,
    check_codesign: bool = True,
    clear_quarantine: bool = True,
    before_swap=None,
) -> dict:
    """Atomically install source_app to dest_app with rollback if the swap fails."""
    dest_app = dest_app.expanduser()
    if dest_app.name != APP_NAME:
        raise UpdateError(f"Destination must end with {APP_NAME}: {dest_app}")
    dest_parent = dest_app.parent
    dest_parent.mkdir(parents=True, exist_ok=True)

    try:
        staging_ctx = tempfile.TemporaryDirectory(prefix=".quishot-update-", dir=dest_parent)
    except PermissionError as exc:
        raise UpdateError(
            f"Cannot write to {dest_parent}. Re-run with --dest ~/Applications/{APP_NAME}."
        ) from exc

    with staging_ctx as stage_name:
        stage_dir = Path(stage_name)
        staged_app = stage_dir / APP_NAME
        if sys.platform == "darwin":
            subprocess.run(["ditto", str(source_app), str(staged_app)], check=True)
        else:
            shutil.copytree(source_app, staged_app, symlinks=True)

        info = verify_app_bundle(staged_app, check_codesign=check_codesign)

        if clear_quarantine and sys.platform == "darwin":
            subprocess.run(["xattr", "-dr", "com.apple.quarantine", str(staged_app)], capture_output=True)
            if check_codesign:
                verify_app_bundle(staged_app, check_codesign=True)

        backup = stage_dir / "previous.app"
        moved_existing = False
        try:
            if dest_app.exists() or dest_app.is_symlink():
                dest_app.rename(backup)
                moved_existing = True
            if before_swap is not None:
                before_swap()
            staged_app.rename(dest_app)
        except Exception:
            if moved_existing and (backup.exists() or backup.is_symlink()) and not (dest_app.exists() or dest_app.is_symlink()):
                backup.rename(dest_app)
            raise
    return info


def run_self_test() -> None:
    """Offline regression test for manifest checks, artifact unpacking, and atomic rollback."""
    with tempfile.TemporaryDirectory(prefix="quishot-updater-test-") as raw_tmp:
        tmp = Path(raw_tmp)

        # 1. Valid single-entry & multi-entry manifest verification
        archive = tmp / ARCHIVE_NAME
        archive.write_bytes(b"quishot-mac-payload-v1")
        digest = sha256_file(archive)
        manifest = tmp / MANIFEST_NAME
        manifest.write_text(
            f"{digest}  {ARCHIVE_NAME}\n"
            f"{'0' * 64}  Quishot-Preview-win-x64.zip\n",
            encoding="utf-8",
        )
        assert verify_checksum(archive, manifest) == digest

        # 2. Tampered archive fails
        archive.write_bytes(b"quishot-mac-payload-TAMPERED")
        try:
            verify_checksum(archive, manifest)
            raise AssertionError("Expected checksum mismatch")
        except UpdateError as exc:
            assert "SHA-256 mismatch" in str(exc)

        # 3. Missing entry fails
        archive.write_bytes(b"quishot-mac-payload-v1")
        manifest.write_text(f"{'0' * 64}  OtherFile.zip\n", encoding="utf-8")
        try:
            verify_checksum(archive, manifest)
            raise AssertionError("Expected missing entry failure")
        except UpdateError as exc:
            assert "missing from" in str(exc)

        # 4. Malformed line & duplicate entry fail
        manifest.write_text("not-a-sha  Quishot-macOS-arm64.zip\n", encoding="utf-8")
        try:
            parse_manifest(manifest)
            raise AssertionError("Expected invalid line failure")
        except UpdateError:
            pass

        manifest.write_text(f"{digest}  {ARCHIVE_NAME}\n{digest}  {ARCHIVE_NAME}\n", encoding="utf-8")
        try:
            parse_manifest(manifest)
            raise AssertionError("Expected duplicate failure")
        except UpdateError as exc:
            assert "Duplicate" in str(exc)

        # 5. Symlink refusal (when platform allows unprivileged symlinks)
        link_manifest = tmp / "linked-SHA256SUMS.txt"
        try:
            link_manifest.symlink_to(manifest)
        except OSError:
            pass
        else:
            try:
                parse_manifest(link_manifest)
                raise AssertionError("Expected symlink refusal")
            except UpdateError as exc:
                assert "linked" in str(exc)

        # 6. Artifact envelope unpacking + path traversal rejection
        manifest.write_text(f"{digest}  {ARCHIVE_NAME}\n", encoding="utf-8")
        good_envelope = tmp / "preview-macos-15.zip"
        with zipfile.ZipFile(good_envelope, "w") as zf:
            zf.write(archive, ARCHIVE_NAME)
            zf.write(manifest, MANIFEST_NAME)
        unpacked_archive, unpacked_manifest = safe_unpack_artifact_envelope(good_envelope, tmp / "env-out")
        assert verify_checksum(unpacked_archive, unpacked_manifest) == digest

        bad_envelope = tmp / "traversal.zip"
        with zipfile.ZipFile(bad_envelope, "w") as zf:
            zf.writestr("../escape.txt", "nope")
        try:
            safe_unpack_artifact_envelope(bad_envelope, tmp / "bad-out")
            raise AssertionError("Expected traversal rejection")
        except UpdateError as exc:
            assert "unsafe path" in str(exc)

        # 7. Release asset selection
        sample_releases = [
            {
                "tag_name": "v0.8.0-preview.1",
                "draft": False,
                "prerelease": True,
                "assets": [
                    {"name": ARCHIVE_NAME, "browser_download_url": "https://example.invalid/pre.zip"},
                    {"name": MANIFEST_NAME, "browser_download_url": "https://example.invalid/pre.txt"},
                ],
            },
            {
                "tag_name": "v0.7.4",
                "draft": False,
                "prerelease": False,
                "assets": [
                    {"name": ARCHIVE_NAME, "browser_download_url": "https://example.invalid/rel.zip"},
                    {"name": MANIFEST_NAME, "browser_download_url": "https://example.invalid/rel.txt"},
                ],
            },
        ]
        assert select_release_assets(sample_releases, include_prerelease=False)[0] == "v0.7.4"
        assert select_release_assets(sample_releases, include_prerelease=True)[0] == "v0.8.0-preview.1"

        # 8. Atomic install, upgrade, and rollback on failure
        def make_fake_bundle(root_dir: Path, version: str) -> Path:
            bundle = root_dir / APP_NAME
            (bundle / "Contents" / "MacOS").mkdir(parents=True, exist_ok=True)
            (bundle / "Contents" / "MacOS" / EXECUTABLE_NAME).write_bytes(b"bin")
            with (bundle / "Contents" / "Info.plist").open("wb") as f:
                plistlib.dump(
                    {
                        "CFBundleIdentifier": BUNDLE_ID,
                        "CFBundleShortVersionString": version,
                    },
                    f,
                )
            return bundle

        apps_dir = tmp / "Applications"
        dest = apps_dir / APP_NAME
        v1 = make_fake_bundle(tmp / "src-v1", "0.7.4")
        v2 = make_fake_bundle(tmp / "src-v2", "0.8.0")
        v3 = make_fake_bundle(tmp / "src-v3", "0.9.0")

        info1 = install_app_bundle(v1, dest, check_codesign=False, clear_quarantine=False)
        assert info1["CFBundleShortVersionString"] == "0.7.4"
        assert verify_app_bundle(dest, check_codesign=False)["CFBundleShortVersionString"] == "0.7.4"

        info2 = install_app_bundle(v2, dest, check_codesign=False, clear_quarantine=False)
        assert info2["CFBundleShortVersionString"] == "0.8.0"
        assert verify_app_bundle(dest, check_codesign=False)["CFBundleShortVersionString"] == "0.8.0"

        def fail_mid_swap() -> None:
            raise OSError("simulated swap failure")

        try:
            install_app_bundle(v3, dest, check_codesign=False, clear_quarantine=False, before_swap=fail_mid_swap)
            raise AssertionError("Expected simulated swap failure")
        except OSError:
            pass
        assert verify_app_bundle(dest, check_codesign=False)["CFBundleShortVersionString"] == "0.8.0"

        # 9. Install destination guard prevents silent duplicate in ~/Applications
        sys_apps = tmp / "sys-apps"
        usr_apps = tmp / "usr-apps"
        sys_apps.mkdir()
        assert resolve_install_dest(sys_apps, usr_apps, lambda _: True) == sys_apps / APP_NAME
        assert resolve_install_dest(sys_apps, usr_apps, lambda _: False) == usr_apps / APP_NAME
        (sys_apps / APP_NAME).mkdir()
        assert resolve_install_dest(sys_apps, usr_apps, lambda _: True) == sys_apps / APP_NAME
        try:
            resolve_install_dest(sys_apps, usr_apps, lambda _: False)
            raise AssertionError("Expected refusal when /Applications/Quishot.app exists and is not writable")
        except UpdateError as exc:
            assert "second copy" in str(exc)

        # 10. Redirect handler strips Authorization across hosts and blocks HTTP downgrades
        handler = SafeRedirectHandler()
        orig_req = urllib.request.Request(
            "https://api.github.com/repos/thefallofdev/quishot/actions/artifacts/1/zip",
            headers=github_headers("secret-token"),
        )
        same_host = handler.redirect_request(
            orig_req, None, 302, "Found", {}, "https://api.github.com/other"
        )
        assert same_host is not None and same_host.get_header("Authorization") == "Bearer secret-token"
        cross_host = handler.redirect_request(
            orig_req, None, 302, "Found", {}, "https://objects.githubusercontent.com/file.zip"
        )
        assert cross_host is not None and cross_host.get_header("Authorization") is None
        try:
            handler.redirect_request(orig_req, None, 302, "Found", {}, "http://objects.githubusercontent.com/file.zip")
            raise AssertionError("Expected non-HTTPS redirect refusal")
        except UpdateError as exc:
            assert "non-HTTPS" in str(exc)

    print("update-mac.py self-test PASS")


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument(
        "--main",
        action="store_true",
        help="Install the latest successful macOS build from GitHub Actions on main.",
    )
    source.add_argument(
        "--run",
        metavar="RUN_ID",
        help="Install the macOS artifact from a specific GitHub Actions run ID.",
    )
    source.add_argument(
        "--release",
        action="store_true",
        help="Install the latest GitHub Release containing the macOS package (default).",
    )
    source.add_argument(
        "--tag",
        metavar="TAG",
        help="Install a specific GitHub Release tag (for example v0.7.4).",
    )
    source.add_argument(
        "--zip",
        type=Path,
        metavar="PATH",
        help="Install from a local Quishot-macOS-arm64.zip or preview-macos-15.zip file.",
    )
    source.add_argument(
        "--local",
        action="store_true",
        help="Build from the local Quishot checkout with tools/preview.py and install.",
    )
    parser.add_argument(
        "--prerelease",
        action="store_true",
        help="Include prereleases when using --release.",
    )
    parser.add_argument(
        "--apple-development",
        action="store_true",
        help="Pass --apple-development to tools/preview.py when using --local.",
    )
    parser.add_argument(
        "--manifest",
        type=Path,
        help="Path to SHA256SUMS.txt when installing from a local --zip.",
    )
    parser.add_argument(
        "--repo",
        default=DEFAULT_REPO,
        help=f"GitHub repository in owner/name format (default: {DEFAULT_REPO}).",
    )
    parser.add_argument(
        "--dest",
        type=Path,
        help="Install path ending in Quishot.app (defaults to /Applications/Quishot.app or ~/Applications/Quishot.app).",
    )
    parser.add_argument(
        "--reset-screen-recording",
        action="store_true",
        help="Run 'tccutil reset ScreenCapture com.thefallofdev.quishot' after installing.",
    )
    parser.add_argument(
        "--no-launch",
        action="store_true",
        help="Install without launching Quishot afterwards.",
    )
    parser.add_argument(
        "--self-test",
        action="store_true",
        help="Run offline self-tests without modifying any installed app.",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)

    if args.self_test:
        run_self_test()
        return 0

    if args.apple_development and not args.local:
        parser.error("--apple-development requires --local")

    if sys.platform != "darwin" or platform.machine() != "arm64":
        raise UpdateError("Quishot for macOS requires an Apple silicon Mac (macOS 14+).")

    dest = args.dest.expanduser() if args.dest else default_install_dest()

    with tempfile.TemporaryDirectory(prefix="quishot-update-work-") as raw_work:
        work_dir = Path(raw_work)

        if args.local:
            source_app = build_local_app(apple_development=args.apple_development)
            source_label = "local build" + (" (Apple Development)" if args.apple_development else " (ad-hoc)")
        else:
            if args.main or args.run:
                archive, manifest, source_label = download_from_main(args.repo, args.run, work_dir)
            elif args.zip:
                archive, manifest, source_label = prepare_local_zip(args.zip, args.manifest, work_dir)
            else:
                archive, manifest, source_label = download_from_release(
                    args.repo, args.tag, args.prerelease, work_dir
                )

            if manifest is not None:
                digest = verify_checksum(archive, manifest)
                print(f"Verified SHA-256 ({digest[:12]}...) against {manifest.name}.")
            else:
                print(f"Note: no {MANIFEST_NAME} beside {archive.name}; verifying code signature only.")

            source_app = extract_app_on_macos(archive, work_dir / "extracted")

        print("Stopping running Quishot (if open)...")
        quit_running_app()

        print(f"Installing {source_label} to {dest}...")
        info = install_app_bundle(source_app, dest, check_codesign=True, clear_quarantine=True)

    version = info.get("CFBundleShortVersionString", "unknown")
    print(f"Installed Quishot {version} at {dest}.")

    dest_resolved = dest.resolve()
    for other_copy in (Path("/Applications") / APP_NAME, Path.home() / "Applications" / APP_NAME):
        if other_copy.resolve() != dest_resolved and (other_copy.exists() or other_copy.is_symlink()):
            print(
                f"\nWarning: another copy of Quishot still exists at {other_copy}.\n"
                "Remove the extra copy so Spotlight and macOS Screen Recording permissions point to the same app."
            )

    if args.reset_screen_recording:
        subprocess.run(["tccutil", "reset", "ScreenCapture", BUNDLE_ID], check=False)
        print("Reset macOS Screen Recording approval for Quishot.")

    if not args.no_launch:
        subprocess.run(["open", "-a", str(dest)], check=True)
        print("Launched Quishot.")

    if not args.apple_development:
        print(
            "\nTip: CI and default local builds use ad-hoc signing. If macOS rejects Screen Recording "
            "even while the toggle looks enabled, quit Quishot and run:\n"
            f"  tccutil reset ScreenCapture {BUNDLE_ID}\n"
            "Then reopen Quishot and re-approve it once."
        )
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except UpdateError as exc:
        print(f"Error: {exc}", file=sys.stderr)
        raise SystemExit(1)
