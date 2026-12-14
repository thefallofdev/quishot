"""Decode the silent --check-video fixture exported by either packaged preview."""
from pathlib import Path
import argparse
import json
import subprocess
import tempfile
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive", type=Path)
parser.add_argument("--effects", action="store_true", help="Check the Mac demo background and moving pointer fixture")
args = parser.parse_args()


def require(value, message):
    if not value:
        raise SystemExit(message)


def rgb(file, time=None):
    seek = ["-ss", time] if time else []
    return subprocess.check_output(["ffmpeg", "-v", "error", *seek, "-i", file,
                                    "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])


with zipfile.ZipFile(args.archive) as archive, tempfile.TemporaryDirectory() as directory:
    require(archive.testzip() is None and sorted(archive.namelist()) ==
            ["moments/001.png", "moments/002.png", "recording.mp4", "timeline.txt"], "Unexpected archive contents")
    video = Path(directory) / "test.mp4"
    video.write_bytes(archive.read("recording.mp4"))
    streams = json.loads(subprocess.check_output([
        "ffprobe", "-v", "error", "-show_entries", "stream=codec_name,width,height,duration",
        "-of", "json", video]))["streams"]
    require(len(streams) == 1 and streams[0]["codec_name"] == "h264", "Expected H.264 without audio")
    width, height = streams[0]["width"], streams[0]["height"]
    lines = archive.read("timeline.txt").decode().splitlines()
    require(lines[:4] == [f"Window recording · {width} × {height} px", "recording.mp4", "", "Marked moments"]
            and len(lines) == 6, "Invalid timeline")
    previous = 0
    positions = []
    for index, line in enumerate(lines[4:], 1):
        time, name = line.split()
        hh, mm, ss = map(float, time.split(":"))
        seconds = hh * 3600 + mm * 60 + ss
        require(previous < seconds < float(streams[0]["duration"]) and name == f"moments/{index:03d}.png",
                "Mark outside video or out of order")
        previous = seconds
        still = Path(directory) / "mark.png"
        still.write_bytes(archive.read(name))
        frame, png = rgb(video, time), rgb(still)
        require(len(frame) == len(png) == width * height * 3, "Frame size mismatch")
        for x, channel in [(width // 4, 0), (3 * width // 4, 2 if index == 1 else 1)]:
            offset = 3 * (width * (height // 2) + x)
            require(png[offset + channel] > 190 and
                    all(abs(frame[i] - png[i]) < 42 for i in range(offset, offset + 3)),
                    f"Video does not match the test pattern at {time}")
        if args.effects:
            # A solid test window can match even if the mark is several frames
            # late. Compare the moving pointer itself at the exported timestamp.
            def center(pixels):
                points = [(x, y) for y in range(height // 5, height // 2, 2)
                          for x in range(width // 6, width * 5 // 6, 2)
                          if min(pixels[(y * width + x) * 3:(y * width + x) * 3 + 3]) > 170]
                require(len(points) >= 25, "Missing cursor ring")
                return tuple(sum(part) / len(part) for part in zip(*points))

            cursor, marked = center(frame), center(png)
            delta = max(abs(a - b) for a, b in zip(cursor, marked))
            require(delta < 5, f"Pointer mismatch at {time} by {delta:.1f} pixels")
            positions.append(cursor)
            corners = [3 * (y * width + x) for x in (10, width - 11) for y in (10, height - 11)]
            require(max(frame[p] for p in corners) - min(frame[p] for p in corners) > 40 and
                    all(abs(frame[p + c] - png[p + c]) < 35 for p in corners for c in range(3)),
                    "Missing or mismatched demo background")
            print(f"PASS encoded and marked pointer centers agree within {delta:.2f} px")
        print(f"PASS {width} x {height} at {time} matches {name}")
    if args.effects:
        require(abs(positions[1][0] - positions[0][0]) > 8, "Pointer did not move between marks")
