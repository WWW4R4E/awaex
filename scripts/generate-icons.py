#!/usr/bin/env python3
"""Generate AwAUI / desktop / web icon assets from the root icon.png.

Sources:
    icon.png (512x512 RGBA)

Outputs:
    src/awaex/Assets/app-icon.png      embedded PNG for WindowOptions.Icon and title bar
    src/awaex.Desktop/app.ico          Windows executable icon (ApplicationIcon)
    src/awaex.Desktop/app.icns         macOS bundle icon
    solidjs2/public/favicon.ico        web demo favicon (multi-size)
    solidjs2/public/awaex-icon.png     web demo PNG icon
"""

from __future__ import annotations

import io
import struct
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "icon.png"
ICO_SIZES = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]

# macOS ICNS chunk types -> pixel size (PNG-encoded payload).
ICNS_CHUNKS = {
    "icp4": 16,
    "icp5": 32,
    "icp6": 64,
    "ic07": 128,
    "ic08": 256,
    "ic09": 512,
    "ic10": 1024,
    "ic11": 32,   # 32x32@2x (rendered at 64x64)
    "ic12": 64,   # 64x64@2x (rendered at 128x128)
    "ic13": 256,  # 256x256@2x (rendered at 512x512)
    "ic14": 512,  # 512x512@2x (rendered at 1024x1024)
}


def resize(src: Image.Image, size: int) -> Image.Image:
    return src.resize((size, size), Image.Resampling.LANCZOS)


def save_ico(
    src: Image.Image,
    path: Path,
    sizes: list[tuple[int, int]],
    bitmap_format: str = "png",
) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    frames = [resize(src, w) for w, _ in sizes]
    # Pass the full-size source as the base image: Pillow skips sizes larger than
    # the base image, so a 16x16 base would silently drop all other frames.
    src.save(
        path,
        format="ICO",
        sizes=sizes,
        append_images=frames[1:],
        bitmap_format=bitmap_format,
    )


def save_icns(src: Image.Image, path: Path) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    chunks = bytearray()
    for chunk_type, size in ICNS_CHUNKS.items():
        buf = io.BytesIO()
        resize(src, size).save(buf, format="PNG", optimize=True)
        payload = buf.getvalue()
        chunks += chunk_type.encode("ascii")
        chunks += struct.pack(">I", 8 + len(payload))
        chunks += payload
    path.write_bytes(b"icns" + struct.pack(">I", 8 + len(chunks)) + bytes(chunks))


def main() -> None:
    src = Image.open(SOURCE).convert("RGBA")
    if src.width != src.height:
        raise ValueError(f"Expected square icon, got {src.size}")

    runtime_png = ROOT / "src/awaex/Assets/app-icon.png"
    runtime_png.parent.mkdir(parents=True, exist_ok=True)
    resize(src, 256).save(runtime_png, format="PNG", optimize=True)

    # Uncompressed BMP frames for the Windows PE resource: maximum compatibility
    # with Explorer, Win32 LoadIcon and NativeAOT's win32icon linker.
    save_ico(src, ROOT / "src/awaex.Desktop/app.ico", ICO_SIZES, bitmap_format="bmp")
    save_icns(src, ROOT / "src/awaex.Desktop/app.icns")

    web_public = ROOT / "solidjs2/public"
    save_ico(src, web_public / "favicon.ico", ICO_SIZES)
    resize(src, 192).save(web_public / "awaex-icon.png", format="PNG", optimize=True)

    print("Generated icon assets from", SOURCE.relative_to(ROOT))


if __name__ == "__main__":
    main()
