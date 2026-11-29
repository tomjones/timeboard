#!/usr/bin/env python3
"""Generate the Timeboard application icon (src/Timeboard/Assets/Timeboard.ico).

The motif is one flap of the board: a flat dark tile with the letter T in the board's highlight yellow,
cut by the split.

Every size is drawn on its own (8x supersampled, with the tile and the split snapped to the target pixel
grid) instead of being scaled down from one master image, so edges stay crisp at 16-32 px.

The .ico is written by hand in the classic layout Windows handles best: 32-bit BMP entries for
16-128 px and a PNG entry for 256 px.

Usage:
    python3 tools/make_icon.py [--out PATH.ico] [--preview SHEET.png]

Requires Python 3 with Pillow 9.1+ (for Image.Resampling / Image.Transpose) and the Bahnschrift font (ships with Windows 10/11).
"""

import argparse
import io
import os
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

SIZES = (16, 24, 32, 48, 64, 128, 256)
SUPERSAMPLE = 8
GLYPH = "T"

# Colors: the board's dark palette, with the tile a step lighter so it separates from a dark taskbar.
TILE_TOP = "#2C2D32"
TILE_BOTTOM = "#25262A"
GLYPH_COLOR = "#F5C242"   # the board's highlight yellow

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_OUT = REPO_ROOT / "src" / "Timeboard" / "Assets" / "Timeboard.ico"


def rgba(hex_color, alpha=255):
    value = hex_color.lstrip("#")
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4)) + (alpha,)


def find_font():
    """Locate Bahnschrift on Windows or from WSL."""
    windir = os.environ.get("WINDIR", r"C:\Windows")
    candidates = [
        Path(windir) / "Fonts" / "bahnschrift.ttf",
        Path("/mnt/c/Windows/Fonts/bahnschrift.ttf"),
    ]
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    sys.exit("make_icon: Bahnschrift (bahnschrift.ttf) not found in " + ", ".join(map(str, candidates)))


def overlay(base, draw_fn):
    """Alpha-composite shapes drawn by draw_fn(ImageDraw) on a transparent layer over `base`."""
    layer = Image.new("RGBA", base.size, (0, 0, 0, 0))
    draw_fn(ImageDraw.Draw(layer))
    base.alpha_composite(layer)


class Layout:
    """Icon geometry in target pixels; integers where they must land on the pixel grid."""

    def __init__(self, size):
        self.size = size
        margin = max(1, round(size * 0.05))
        self.tile_h = size - 2 * margin
        self.tile_w = round(self.tile_h / 1.2)
        self.tile_x = (size - self.tile_w) // 2
        self.tile_y = margin
        self.radius = self.tile_w * 0.12

        # The split is a gap: whatever is behind the icon shows through it, as the background does on the board.
        self.split_h = max(1, round(self.tile_h * 0.016))
        self.split_y = self.tile_y + (self.tile_h - self.split_h) // 2

        self.rimmed = size >= 24     # light rim so the tile reads on dark backgrounds

        # Small sizes get a heavier, slightly larger letter so it survives the reduction.
        self.glyph_weight = "Bold" if size <= 24 else "SemiBold"
        self.cap_height = self.tile_h * (0.62 if size <= 24 else 0.56)


def render(size, font_path):
    geo = Layout(size)
    k = SUPERSAMPLE

    def box(x, y, w, h):
        return (x * k, y * k, (x + w) * k - 1, (y + h) * k - 1)

    canvas = Image.new("RGBA", (size * k, size * k), (0, 0, 0, 0))
    tile_box = box(geo.tile_x, geo.tile_y, geo.tile_w, geo.tile_h)
    radius = geo.radius * k

    # Tile body: two flat halves, the lower one a tone darker.
    split_top = geo.split_y * k
    split_bottom = (geo.split_y + geo.split_h) * k
    body = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    tile_x0, tile_y0, tile_x1, tile_y1 = tile_box[0], tile_box[1], tile_box[2] + 1, tile_box[3] + 1
    body.paste(rgba(TILE_TOP), (tile_x0, tile_y0, tile_x1, split_top))
    body.paste(rgba(TILE_BOTTOM), (tile_x0, split_top, tile_x1, tile_y1))

    # Letter, cap height centered on the split (as on the board).
    font = ImageFont.truetype(str(font_path), 100)
    font.set_variation_by_name(geo.glyph_weight)
    left, top, right, bottom = font.getbbox(GLYPH, anchor="ls")
    font = ImageFont.truetype(str(font_path), round(100 * geo.cap_height * k / -top))
    font.set_variation_by_name(geo.glyph_weight)
    left, top, right, bottom = font.getbbox(GLYPH, anchor="ls")
    split_center = (split_top + split_bottom) / 2
    glyph_x = (tile_x0 + tile_x1) / 2 - (left + right) / 2
    glyph_y = split_center - top / 2
    overlay(body, lambda d: d.text((glyph_x, glyph_y), GLYPH, font=font, fill=rgba(GLYPH_COLOR), anchor="ls"))

    if geo.rimmed:
        # 1 px light rim: keeps the dark tile visible on dark backgrounds.
        overlay(body, lambda d: d.rounded_rectangle(tile_box, radius, outline=(255, 255, 255, 26), width=k))

    mask = Image.new("L", canvas.size, 0)
    draw = ImageDraw.Draw(mask)
    draw.rounded_rectangle(tile_box, radius, fill=255)
    draw.rectangle((tile_x0, split_top, tile_x1, split_bottom - 1), fill=0)
    tile = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    tile.paste(body, (0, 0), mask)
    canvas.alpha_composite(tile)

    return canvas.resize((size, size), Image.Resampling.BOX)


def bmp_entry(image):
    """A 32-bit BGRA DIB icon entry: BITMAPINFOHEADER, bottom-up XOR pixels, then the 1-bpp AND mask."""
    width, height = image.size
    header = struct.pack("<IiiHHIIiiII", 40, width, height * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = image.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    mask_stride = ((width + 31) // 32) * 4
    mask = bytearray()
    for y in range(height - 1, -1, -1):
        row = bytearray(mask_stride)
        for x in range(width):
            if image.getpixel((x, y))[3] == 0:
                row[x // 8] |= 0x80 >> (x % 8)
        mask += row
    return header + pixels + bytes(mask)


def png_entry(image):
    buffer = io.BytesIO()
    image.save(buffer, format="PNG", optimize=True)
    return buffer.getvalue()


def write_ico(path, images):
    entries = [png_entry(im) if im.width >= 256 else bmp_entry(im) for im in images]
    offset = 6 + 16 * len(images)
    directory = struct.pack("<HHH", 0, 1, len(images))
    for image, data in zip(images, entries):
        dim = image.width % 256  # 256 is stored as 0
        directory += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(directory + b"".join(entries))


def write_preview(path, images):
    """Every size at 1x (and the small ones also at 4x) on light and dark backgrounds, for eyeballing."""
    zoom, pad, zoom_limit = 4, 16, 48
    width = sum(im.width * (1 + (zoom if im.width <= zoom_limit else 0)) + 3 * pad for im in images) + pad
    row_h = max(max(im.height for im in images), zoom_limit * zoom) + pad * 2
    sheet = Image.new("RGBA", (width, row_h * 2), (0, 0, 0, 255))
    for row, background in enumerate(((243, 243, 243, 255), (32, 32, 32, 255))):
        sheet.paste(background, (0, row * row_h, width, (row + 1) * row_h))
        x = pad
        for image in images:
            y = row * row_h + pad
            sheet.alpha_composite(image, (x, y))
            x += image.width + pad
            if image.width <= zoom_limit:
                big = image.resize((image.width * zoom, image.height * zoom), Image.Resampling.NEAREST)
                sheet.alpha_composite(big, (x, y))
                x += big.width
            x += 2 * pad
    path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(path)


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT, help="output .ico (default: %(default)s)")
    parser.add_argument("--preview", type=Path, help="also write a PNG contact sheet of all sizes")
    args = parser.parse_args()

    font_path = find_font()
    images = [render(size, font_path) for size in SIZES]
    write_ico(args.out, images)
    print(f"wrote {args.out} ({', '.join(map(str, SIZES))} px)")
    if args.preview:
        write_preview(args.preview, images)
        print(f"wrote {args.preview}")


if __name__ == "__main__":
    main()
