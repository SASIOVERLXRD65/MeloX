"""Pack existing MeloX Desktop PNGs into the shared Windows icon without re-encoding."""
from pathlib import Path
import struct

root = Path(__file__).resolve().parents[1]
source = root.parent / "MeloXDesktop/Assets.xcassets/AppIcon.appiconset"
sizes = (16, 32, 64, 128, 256)
directory = bytearray(struct.pack("<HHH", 0, 1, len(sizes)))
payload = bytearray()
for size in sizes:
    png = (source / f"AppIcon-{size}.png").read_bytes()
    assert struct.unpack(">II", png[16:24]) == (size, size)
    offset = 6 + 16 * len(sizes) + len(payload)
    directory.extend(struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(png), offset))
    payload.extend(png)
(root / "App/mark.ico").write_bytes(directory + payload)
