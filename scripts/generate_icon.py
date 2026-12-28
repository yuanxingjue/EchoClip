"""Generates the multi-resolution EchoClip application icon."""

from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "src" / "EchoClip" / "Assets" / "App.ico"
PREVIEW = ROOT / "docs" / "icon.png"


def lerp(a: float, b: float, t: float) -> int:
    return round(a + (b - a) * t)


def make_icon(size: int = 512) -> Image.Image:
    scale = 4
    s = size * scale
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    px = img.load()

    # Diagonal blue-to-teal squircle background.
    radius = int(s * 0.225)
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, s - 1, s - 1), radius=radius, fill=255)
    gradient = Image.new("RGBA", (s, s))
    gp = gradient.load()
    for y in range(s):
        for x in range(s):
            t = (x + y) / (2 * s)
            gp[x, y] = (
                lerp(37, 13, t),
                lerp(99, 148, t),
                lerp(235, 136, t),
                255,
            )
    img.paste(gradient, (0, 0), mask)

    d = ImageDraw.Draw(img)
    # Soft highlight in the upper-left corner.
    highlight = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    hd = ImageDraw.Draw(highlight)
    hd.ellipse((-s * 0.18, -s * 0.26, s * 0.66, s * 0.55), fill=(255, 255, 255, 42))
    highlight = highlight.filter(ImageFilter.GaussianBlur(s * 0.025))
    img.alpha_composite(Image.composite(highlight, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))
    d = ImageDraw.Draw(img)

    # Back sheet: hints at clipboard history.
    back_box = (s * 0.285, s * 0.185, s * 0.765, s * 0.635)
    d.rounded_rectangle(
        back_box,
        radius=s * 0.072,
        fill=(255, 255, 255, 88),
    )

    # Front clipboard sheet with a subtle shadow.
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    sd.rounded_rectangle(
        (s * 0.235, s * 0.265, s * 0.745, s * 0.885),
        radius=s * 0.082,
        fill=(8, 35, 83, 82),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(s * 0.02))
    img.alpha_composite(shadow)
    d = ImageDraw.Draw(img)

    sheet = (s * 0.225, s * 0.235, s * 0.735, s * 0.855)
    d.rounded_rectangle(sheet, radius=s * 0.082, fill=(250, 252, 255, 255))

    # Top clip.
    d.rounded_rectangle(
        (s * 0.365, s * 0.165, s * 0.595, s * 0.315),
        radius=s * 0.062,
        fill=(13, 70, 128, 255),
    )
    d.rounded_rectangle(
        (s * 0.43, s * 0.205, s * 0.53, s * 0.24),
        radius=s * 0.018,
        fill=(235, 247, 255, 255),
    )

    # Three compact text lines, with the middle one shortened like a snippet.
    ink = (24, 78, 143, 255)
    for y, left, right in (
        (0.415, 0.325, 0.635),
        (0.54, 0.325, 0.575),
        (0.665, 0.395, 0.615),
    ):
        d.rounded_rectangle(
            (s * left, s * y, s * right, s * (y + 0.052)),
            radius=s * 0.026,
            fill=ink,
        )

    # Echo / return arrow in the bottom-right, colored warm for contrast.
    accent_center = (s * 0.67, s * 0.70)
    d.ellipse(
        (
            accent_center[0] - s * 0.135,
            accent_center[1] - s * 0.135,
            accent_center[0] + s * 0.135,
            accent_center[1] + s * 0.135,
        ),
        fill=(255, 179, 71, 255),
        outline=(255, 249, 236, 255),
        width=max(1, int(s * 0.018)),
    )
    # Tiny check-like return arrow.
    pts = [(s * 0.618, s * 0.70), (s * 0.657, s * 0.739), (s * 0.728, s * 0.652)]
    d.line(pts, fill=(63, 43, 15, 255), width=int(s * 0.034), joint="curve")

    return img.resize((size, size), Image.Resampling.LANCZOS)


def main() -> None:
    OUT.parent.mkdir(parents=True, exist_ok=True)
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)
    master = make_icon(512)
    master.save(PREVIEW)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    icons = [master.resize((n, n), Image.Resampling.LANCZOS) for n in sizes]
    icons[-1].save(OUT, format="ICO", sizes=[(n, n) for n in sizes], append_images=icons[:-1])
    print(f"Wrote {OUT} and {PREVIEW}")


if __name__ == "__main__":
    main()
