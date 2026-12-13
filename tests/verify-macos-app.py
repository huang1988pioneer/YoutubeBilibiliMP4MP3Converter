"""Check the actual single-file app before packaging it into a DMG."""
import mmap
import plistlib
import sys
from pathlib import Path

contents = Path(sys.argv[1]) / "Contents"
runtime = Path(sys.argv[2])
with (contents / "Info.plist").open("rb") as stream:
    info = plistlib.load(stream)

icon = contents / "Resources" / (info["CFBundleIconFile"] + ".icns")
expected = Path(__file__).resolve().parents[1] / "Assets" / "AppIcon.icns"
if not icon.is_file() or icon.read_bytes() != expected.read_bytes():
    raise SystemExit("Missing or incorrect macOS app icon")

# The compressed .NET 8 bundle crashed during the first concurrent TLS
# handshakes on Apple Silicon. Check the shipped bytes, not just build flags.
executable = contents / "MacOS" / info["CFBundleExecutable"]
with executable.open("rb") as stream, mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as bundle:
    for assembly in ("System.Net.Http.dll", "System.Net.Security.dll"):
        if bundle.find((runtime / assembly).read_bytes()) < 0:
            raise SystemExit(f"{assembly} must be embedded uncompressed in {executable}")

print(f"Verified app icon and uncompressed TLS assemblies in {executable}")
