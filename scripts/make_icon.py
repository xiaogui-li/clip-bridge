"""Generate the ClipBridge application icon (multi-size ICO).

New mark: two endpoint blocks (local / cloud desktop) joined by a green bridge
arch with a left-pointing arrow, showing selected text flowing back to this PC.
"""
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parent.parent / "src" / "ClipBridge" / "clipbridge.ico"
PREVIEW = Path(__file__).resolve().parent / "clipbridge-icon-preview.png"

BG = (11, 18, 32, 255)           # deep navy badge
EDGE = (51, 65, 85, 255)         # subtle border
LOCAL = (56, 189, 248, 255)      # local receiver endpoint
REMOTE = (148, 163, 184, 255)    # cloud desktop sender endpoint
GREEN = (74, 222, 128, 255)      # bridge / transfer accent
GREEN_DARK = (22, 163, 74, 255)


def draw_base(size):
    """Render a single high-resolution frame; ICO frames are downscaled from it.
    @author xiaogui
    @since 2026-11-30 15:49:16
    """
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    pad = int(size * 0.07)
    d.rounded_rectangle(
        [pad, pad, size - pad, size - pad],
        radius=int(size * 0.24), fill=BG, outline=EDGE,
        width=max(2, int(size * 0.012)),
    )

    node_w, node_h = int(size * 0.17), int(size * 0.28)
    cy = int(size * 0.58)
    left_x, right_x = int(size * 0.15), int(size * 0.68)
    d.rounded_rectangle(
        [left_x, cy - node_h // 2, left_x + node_w, cy + node_h // 2],
        radius=int(size * 0.04), fill=LOCAL,
    )
    d.rounded_rectangle(
        [right_x, cy - node_h // 2, right_x + node_w, cy + node_h // 2],
        radius=int(size * 0.04), fill=REMOTE,
    )

    # bridge arch from local endpoint to cloud endpoint
    arch = [int(size * 0.27), int(size * 0.28), int(size * 0.73), int(size * 0.64)]
    d.arc(arch, start=180, end=360, fill=GREEN, width=max(2, int(size * 0.032)))

    # arrow head on the left end: text flows back to this PC
    ax, ay = int(size * 0.27), int(size * 0.46)
    head = int(size * 0.055)
    d.polygon([(ax, ay), (ax + head, ay - head), (ax + head, ay + head)], fill=GREEN)

    # three transfer dots under the bridge
    dot = max(2, int(size * 0.012))
    for frac in (0.42, 0.50, 0.58):
        cx = int(size * frac)
        cy_dot = int(size * 0.79)
        d.ellipse([cx - dot, cy_dot - dot, cx + dot, cy_dot + dot], fill=GREEN_DARK)

    return img


def main():
    """Write the multi-frame ICO plus a PNG preview for visual checking.
    @author xiaogui
    @since 2026-11-30 15:49:24
    """
    master = draw_base(1024).convert("RGBA")
    sizes = [16, 24, 32, 48, 64, 128, 256]
    OUT.parent.mkdir(parents=True, exist_ok=True)
    master.save(OUT, format="ICO", sizes=[(s, s) for s in sizes])
    master.resize((256, 256), Image.Resampling.LANCZOS).save(PREVIEW)
    print(f"icon written: {OUT} ({OUT.stat().st_size} bytes)")
    print(f"preview written: {PREVIEW}")


if __name__ == "__main__":
    main()
