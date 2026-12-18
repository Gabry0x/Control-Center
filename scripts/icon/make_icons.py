"""Builds the Windows icons from scripts/icon/app-icon.svg (the Android icon is vector XML, drawn by hand from the same SVG).

Outputs:
  windows-agent/src/PcControlCenter.Agent/Desktop/app.ico   16..256 px (exe, tray, shortcuts, uninstall entry)
  scripts/installer/wizard-image.bmp, wizard-image-2x.bmp   Inno Setup welcome panel (164x314 and 328x628)
  scripts/installer/wizard-small.bmp, wizard-small-2x.bmp   Inno Setup header image (55x55 and 110x110)

Usage: pip install cairosvg pillow && python scripts/icon/make_icons.py
"""
import io
import re
from pathlib import Path

import cairosvg
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
MASTER = (ROOT / "scripts/icon/app-icon.svg").read_text(encoding="utf-8")
ICO = ROOT / "windows-agent/src/PcControlCenter.Agent/Desktop/app.ico"
INSTALLER = ROOT / "scripts/installer"

_inner = re.search(r"<svg[^>]*>(.*)</svg>", MASTER, re.S).group(1)


def tile_svg() -> str:
    """The visible 72x72 part of the adaptive grid, as a rounded tile with transparent corners (Windows look)."""
    return (
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="18 18 72 72">'
        '<clipPath id="tile"><rect x="18" y="18" width="72" height="72" rx="16"/></clipPath>'
        f'<g clip-path="url(#tile)">{_inner}</g></svg>'
    )


def render(svg: str, w: int, h: int) -> Image.Image:
    png = cairosvg.svg2png(bytestring=svg.encode(), output_width=w, output_height=h)
    return Image.open(io.BytesIO(png)).convert("RGBA")


def wizard_svg(w: int, h: int) -> str:
    """Night gradient panel with the icon in the upper part (matches the app's Aurora look)."""
    s = w / 164
    size = 112 * s
    x, y = (w - size) / 2, 70 * s
    icon = tile_svg().replace('<svg xmlns="http://www.w3.org/2000/svg" viewBox="18 18 72 72">',
                              f'<svg x="{x}" y="{y}" width="{size}" height="{size}" viewBox="18 18 72 72">')
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="{w}" height="{h}" viewBox="0 0 {w} {h}">'
        '<defs><linearGradient id="panel" x1="0" y1="0" x2="0" y2="1">'
        '<stop offset="0" stop-color="#2A1B6B"/><stop offset="1" stop-color="#07060F"/></linearGradient></defs>'
        f'<rect width="{w}" height="{h}" fill="url(#panel)"/>{icon}</svg>'
    )


def to_bmp(img: Image.Image, path: Path, bg=(255, 255, 255)) -> None:
    flat = Image.new("RGB", img.size, bg)
    flat.paste(img, mask=img.split()[3])
    flat.save(path, format="BMP")


def main() -> None:
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [render(tile_svg(), n, n) for n in sizes]
    frames[-1].save(ICO, format="ICO", sizes=[(n, n) for n in sizes], append_images=frames[:-1], bitmap_format="bmp")
    for name, (w, h) in {"wizard-image": (164, 314), "wizard-image-2x": (328, 628)}.items():
        to_bmp(render(wizard_svg(w, h), w, h), INSTALLER / f"{name}.bmp")
    for name, n in {"wizard-small": 55, "wizard-small-2x": 110}.items():
        to_bmp(render(tile_svg(), n, n), INSTALLER / f"{name}.bmp")
    print("icons written:", ICO.relative_to(ROOT), "and installer images in", INSTALLER.relative_to(ROOT))


if __name__ == "__main__":
    main()
