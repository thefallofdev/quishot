"""Build or verify a manifest for explicitly selected, final release files."""
import argparse
import hashlib
from pathlib import Path


def manifest(paths):
    entries = []
    for path in sorted(paths, key=lambda p: p.name):
        if (not path.is_file() or path.is_symlink() or not path.stat().st_size or
                path.name == "SHA256SUMS.txt" or any(c in path.name for c in "\r\n\\")):
            raise ValueError(f"Invalid release file: {path}")
        digest = hashlib.sha256()
        with path.open("rb") as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(chunk)
        entries.append(f"{digest.hexdigest()}  {path.name}\n")
    return "".join(entries).encode("utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify", action="store_true")
    parser.add_argument("files", type=Path, nargs="+")
    args = parser.parse_args()
    if len({p.name for p in args.files}) != len(args.files) or len({p.parent for p in args.files}) != 1:
        parser.error("Use unique files in one directory")
    output = args.files[0].with_name("SHA256SUMS.txt")
    if output.is_symlink():
        parser.error("Refusing a linked manifest")
    expected = manifest(args.files)
    if args.verify:
        if output.read_bytes() != expected:
            parser.error("Release files do not match SHA256SUMS.txt")
        print("Verified", output)
    else:
        output.write_bytes(expected)
        print(output)
