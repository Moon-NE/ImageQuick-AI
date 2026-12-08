"""Draw ImageQuick AI's original Q / landscape mark. Requires Pillow."""
from pathlib import Path

from PIL import Image, ImageDraw


def draw_mark():
    # Design coordinates are in a 256-unit tile. Supersample for small shell icons.
    factor = 4
    image = Image.new("RGBA", (256 * factor, 256 * factor))
    pen = ImageDraw.Draw(image)

    def points(values):
        return tuple(int(v * factor) for v in values)

    pen.rounded_rectangle(points((8, 8, 248, 248)), radius=55 * factor, fill="#104640")
    pen.ellipse(points((43, 40, 203, 200)), fill="#ECF7D9")
    pen.ellipse(points((65, 62, 181, 178)), fill="#104640")
    # A panorama within the Q: a warm sun and a folded, two-tone ridge.
    pen.ellipse(points((123, 76, 151, 104)), fill="#FFBD60")
    pen.polygon(points((74, 144, 103, 103, 150, 162, 88, 162)), fill="#88DDAC")
    pen.polygon(points((108, 162, 139, 121, 170, 151, 156, 162)), fill="#40B99A")
    pen.polygon(points((146, 166, 165, 147, 221, 202, 202, 221)), fill="#ECF7D9")
    return image.resize((256, 256), Image.Resampling.LANCZOS)


if __name__ == "__main__":
    target = Path(__file__).resolve().parents[1] / "src" / "ImageQuickAI.ico"
    draw_mark().save(target, sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 256)])
