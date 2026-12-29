#!/usr/bin/env python3
"""Generate the multi-resolution Endfield Industries Windows icon (.ico).

Renders a 2x-supersampled (2048x2048) master emblem matching the exact
Endfield Industries SVG mark in Endfield.Launcher/Ui/index.html and
AdminConsoleHtml.cs, downscales to a 1024x1024 master, and packs crisp
LANCZOS-resampled frames at 16, 24, 32, 48, 64, 128, and 256 px into
ef-server/src/Endfield.Launcher/Assets/endfield-launcher.ico.
"""

from __future__ import annotations

import argparse
import io
import math
import struct
from pathlib import Path
from typing import Iterable

from PIL import Image, ImageChops, ImageDraw, ImageFilter

SIZES: tuple[int, ...] = (16, 24, 32, 48, 64, 128, 256)
MASTER_SIZE = 1024
SUPERSAMPLE = 2
CANVAS = MASTER_SIZE * SUPERSAMPLE  # 2048x2048 for razor-sharp AA


def _rounded_polygon_points(
    vertices: list[tuple[float, float]],
    radii: list[float],
    segments: int = 16,
) -> list[tuple[float, float]]:
    """Build a dense polygon outline with smoothly rounded corners."""
    n = len(vertices)
    out: list[tuple[float, float]] = []
    for i in range(n):
        p_prev = vertices[(i - 1) % n]
        p_curr = vertices[i]
        p_next = vertices[(i + 1) % n]
        r = radii[i]

        v1x, v1y = p_prev[0] - p_curr[0], p_prev[1] - p_curr[1]
        v2x, v2y = p_next[0] - p_curr[0], p_next[1] - p_curr[1]
        len1 = math.hypot(v1x, v1y)
        len2 = math.hypot(v2x, v2y)
        if r <= 0.0 or len1 < 1e-6 or len2 < 1e-6:
            out.append(p_curr)
            continue

        u1x, u1y = v1x / len1, v1y / len1
        u2x, u2y = v2x / len2, v2y / len2
        dot = max(-1.0, min(1.0, u1x * u2x + u1y * u2y))
        angle = math.acos(dot)
        half = angle / 2.0
        if half < 1e-4 or abs(math.pi - angle) < 1e-4:
            out.append(p_curr)
            continue

        tan_half = math.tan(half)
        dist = min(r / tan_half, len1 * 0.45, len2 * 0.45)
        actual_r = dist * tan_half

        t1 = (p_curr[0] + u1x * dist, p_curr[1] + u1y * dist)
        t2 = (p_curr[0] + u2x * dist, p_curr[1] + u2y * dist)

        # Bisector points toward the arc center.
        bx, by = u1x + u2x, u1y + u2y
        blen = math.hypot(bx, by)
        if blen < 1e-6:
            out.append(p_curr)
            continue
        bx, by = bx / blen, by / blen
        center_dist = actual_r / math.sin(half)
        cx = p_curr[0] + bx * center_dist
        cy = p_curr[1] + by * center_dist

        a1 = math.atan2(t1[1] - cy, t1[0] - cx)
        a2 = math.atan2(t2[1] - cy, t2[0] - cx)
        da = a2 - a1
        while da > math.pi:
            da -= 2.0 * math.pi
        while da < -math.pi:
            da += 2.0 * math.pi

        for step in range(segments + 1):
            theta = a1 + da * (step / segments)
            out.append((cx + math.cos(theta) * actual_r, cy + math.sin(theta) * actual_r))

    return out


def _badge_polygon(
    inset: float,
    tr_chamfer: float,
    corner_chamfer: float,
    tr_radius: float,
    other_radius: float,
) -> list[tuple[float, float]]:
    """Chamfered industrial squircle with bold 45-deg cut at top-right."""
    lo = inset
    hi = CANVAS - inset
    c = corner_chamfer
    tr = tr_chamfer

    vertices = [
        (lo + c, lo),        # 0: top-left upper
        (hi - tr, lo),       # 1: top-right cut start
        (hi, lo + tr),       # 2: top-right cut end
        (hi, hi - c),        # 3: bottom-right upper
        (hi - c, hi),        # 4: bottom-right lower
        (lo + c, hi),        # 5: bottom-left lower
        (lo, hi - c),        # 6: bottom-left upper
        (lo, lo + c),        # 7: top-left lower
    ]
    radii = [
        other_radius,
        tr_radius,
        tr_radius,
        other_radius,
        other_radius,
        other_radius,
        other_radius,
        other_radius,
    ]
    return _rounded_polygon_points(vertices, radii, segments=18)


def _linear_vertical_gradient(
    size: int,
    top_rgb: tuple[int, int, int],
    bot_rgb: tuple[int, int, int],
) -> Image.Image:
    """Fast 1D vertical gradient stretched horizontally."""
    strip = Image.new("RGBA", (1, size))
    px = strip.load()
    for y in range(size):
        t = y / max(1, size - 1)
        r = int(round(top_rgb[0] + (bot_rgb[0] - top_rgb[0]) * t))
        g = int(round(top_rgb[1] + (bot_rgb[1] - top_rgb[1]) * t))
        b = int(round(top_rgb[2] + (bot_rgb[2] - top_rgb[2]) * t))
        px[0, y] = (r, g, b, 255)
    return strip.resize((size, size), Image.Resampling.NEAREST)


def _radial_glow(
    size: int,
    center: tuple[float, float],
    radius: float,
    rgb: tuple[int, int, int],
    max_alpha: int,
) -> Image.Image:
    """Subtle radial lighting accent inside the obsidian badge."""
    small = 256
    scale = small / size
    cx, cy = center[0] * scale, center[1] * scale
    rad = max(1.0, radius * scale)
    img = Image.new("RGBA", (small, small), (0, 0, 0, 0))
    px = img.load()
    for y in range(small):
        dy = y - cy
        for x in range(small):
            dx = x - cx
            d = math.hypot(dx, dy) / rad
            if d < 1.0:
                falloff = (1.0 - d * d) ** 2
                px[x, y] = (rgb[0], rgb[1], rgb[2], int(round(max_alpha * falloff)))
    return img.resize((size, size), Image.Resampling.BICUBIC)


def _make_mask(poly: list[tuple[float, float]]) -> Image.Image:
    mask = Image.new("L", (CANVAS, CANVAS), 0)
    draw = ImageDraw.Draw(mask)
    draw.polygon(poly, fill=255)
    return mask


def render_master_1024() -> Image.Image:
    """Render the razor-sharp 1024x1024 master RGBA Endfield Industries icon."""
    s = SUPERSAMPLE
    canvas = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))

    # 1. Outer crisp silhouette (dark edge hairline for light-background separation)
    outer_inset = 52 * s
    tr_chamfer = 232 * s
    corner_chamfer = 112 * s

    outer_poly = _badge_polygon(
        inset=outer_inset,
        tr_chamfer=tr_chamfer,
        corner_chamfer=corner_chamfer,
        tr_radius=34 * s,
        other_radius=92 * s,
    )
    outer_mask = _make_mask(outer_poly)

    # Outer dark framing shell (#0B0C0F) so the icon pops cleanly on white Explorer windows
    outer_shell = Image.new("RGBA", (CANVAS, CANVAS), (11, 12, 15, 255))
    canvas.paste(outer_shell, (0, 0), outer_mask)

    # 2. Crisp metallic rim (#3D4556 top -> #2A303D bottom, centered on #2F3542)
    rim_inset = outer_inset + 10 * s
    rim_poly = _badge_polygon(
        inset=rim_inset,
        tr_chamfer=tr_chamfer - 4 * s,
        corner_chamfer=corner_chamfer - 4 * s,
        tr_radius=30 * s,
        other_radius=86 * s,
    )
    rim_mask = _make_mask(rim_poly)
    rim_grad = _linear_vertical_gradient(CANVAS, (64, 72, 88), (42, 48, 60))
    canvas.paste(rim_grad, (0, 0), rim_mask)

    # 3. Inner dark obsidian body (#1B1E26 top -> #111215 bottom subtle vertical gradient)
    body_inset = rim_inset + 24 * s
    body_poly = _badge_polygon(
        inset=body_inset,
        tr_chamfer=tr_chamfer - 14 * s,
        corner_chamfer=corner_chamfer - 14 * s,
        tr_radius=24 * s,
        other_radius=74 * s,
    )
    body_mask = _make_mask(body_poly)
    body_grad = _linear_vertical_gradient(CANVAS, (27, 30, 38), (17, 18, 21))

    # Subtle industrial spotlight behind the centered emblem
    center_glow = _radial_glow(
        CANVAS,
        center=(512 * s, 488 * s),
        radius=440 * s,
        rgb=(46, 52, 66),
        max_alpha=72,
    )
    # Very faint Volt Yellow ambient kiss near top-right bar
    accent_glow = _radial_glow(
        CANVAS,
        center=(790 * s, 224 * s),
        radius=260 * s,
        rgb=(255, 230, 0),
        max_alpha=24,
    )
    body_layer = Image.alpha_composite(body_grad, center_glow)
    body_layer = Image.alpha_composite(body_layer, accent_glow)

    # Subtle inner technical frame lines clipped to body (crisp at 128-256px, clean at 32px)
    tech_layer = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    tdraw = ImageDraw.Draw(tech_layer)

    # Subtle inset chamfered tactical border frame
    frame_inset = body_inset + 42 * s
    frame_poly = _badge_polygon(
        inset=frame_inset,
        tr_chamfer=tr_chamfer - 32 * s,
        corner_chamfer=corner_chamfer - 28 * s,
        tr_radius=16 * s,
        other_radius=54 * s,
    )
    tdraw.line(frame_poly + [frame_poly[0]], fill=(54, 62, 78, 95), width=int(5 * s), joint="curve")

    # Subtle bottom-left precision micro-notch to balance top-right yellow bar
    bl_x1 = 152 * s
    bl_y1 = 836 * s
    bl_bar = [
        (bl_x1, bl_y1),
        (bl_x1 + 118 * s, bl_y1),
        (bl_x1 + 102 * s, bl_y1 + 20 * s),
        (bl_x1, bl_y1 + 20 * s),
    ]
    tdraw.polygon(bl_bar, fill=(58, 66, 82, 165))

    body_layer = Image.alpha_composite(body_layer, tech_layer)
    canvas.paste(body_layer, (0, 0), body_mask)

    # 4. Bold 45-degree Top-Right Volt Yellow (#FFE600) diagonal indicator bar
    # Perfectly parallel to the top-right 45-deg chamfer (x - y = const),
    # with horizontal top cut and vertical right cut matching the badge grid.
    hi_b = CANVAS - body_inset
    lo_b = body_inset
    tr_b = tr_chamfer - 14 * s

    c_chamfer = (hi_b - tr_b) - lo_b
    d_outer = 14.0 * s
    d_inner = 56.0 * s
    c_outer = c_chamfer - d_outer * math.sqrt(2.0)
    c_inner = c_chamfer - d_inner * math.sqrt(2.0)

    y_bar_top = lo_b + 20.0 * s
    x_bar_right = hi_b - 20.0 * s

    tr_bar_poly = [
        (y_bar_top + c_inner, y_bar_top),          # top-left (horizontal top edge)
        (y_bar_top + c_outer, y_bar_top),          # top-right
        (x_bar_right, x_bar_right - c_outer),      # bottom-right (vertical right edge)
        (x_bar_right, x_bar_right - c_inner),      # bottom-left
    ]

    # Clean dark notch underneath bar so the faint inner hairline never bleeds through
    bar_notch = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    bn_draw = ImageDraw.Draw(bar_notch)
    c_notch_out = c_outer + 10.0 * s
    c_notch_in = c_inner - 10.0 * s
    notch_poly = [
        (y_bar_top - 6 * s + c_notch_in, y_bar_top - 6 * s),
        (y_bar_top - 6 * s + c_notch_out, y_bar_top - 6 * s),
        (x_bar_right + 6 * s, x_bar_right + 6 * s - c_notch_out),
        (x_bar_right + 6 * s, x_bar_right + 6 * s - c_notch_in),
    ]
    bn_draw.polygon(notch_poly, fill=(21, 23, 29, 255))
    canvas.paste(bar_notch, (0, 0), ImageChops.multiply(bar_notch.getchannel("A"), body_mask))

    # Subtle shadow under top-right indicator bar
    bar_shadow = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    bs_draw = ImageDraw.Draw(bar_shadow)
    bs_draw.polygon([(x, y + 8 * s) for (x, y) in tr_bar_poly], fill=(0, 0, 0, 120))
    bar_shadow = bar_shadow.filter(ImageFilter.GaussianBlur(radius=10 * s))
    bar_shadow_clipped = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    bar_shadow_clipped.paste(bar_shadow, (0, 0), body_mask)
    canvas = Image.alpha_composite(canvas, bar_shadow_clipped)

    bar_mask = _make_mask(tr_bar_poly)
    bar_mask = ImageChops.multiply(bar_mask, body_mask)
    bar_fill = _linear_vertical_gradient(CANVAS, (255, 240, 64), (255, 230, 0))
    canvas.paste(bar_fill, (0, 0), bar_mask)

    # 5. Centered Bold Endfield Industries Geometric Emblem
    # Exact SVG paths from ef-server/src/Endfield.Launcher/Ui/index.html (48x48 viewBox):
    #   Upper bar: M 8 14 H 39 L 32 22 H 15 L 8 14 Z
    #   Lower bar: M 12 26 H 40 L 32.5 34 H 12 V 26 Z
    # Matches AdminConsoleHtml.cs brand-mark 100%.
    emblem_scale = 18.6 * s  # 32 SVG units -> ~595 px at 1024x1024 with generous breathing room
    cx_svg, cy_svg = 24.0, 24.0
    cx_out, cy_out = 504.0 * s, 538.0 * s  # optically centered against top-right accent

    def _map_svg(pts: Iterable[tuple[float, float]]) -> list[tuple[float, float]]:
        return [
            (cx_out + (x - cx_svg) * emblem_scale, cy_out + (y - cy_svg) * emblem_scale)
            for (x, y) in pts
        ]

    upper_bar = _map_svg([(8.0, 14.0), (39.0, 14.0), (32.0, 22.0), (15.0, 22.0)])
    lower_bar = _map_svg([(12.0, 26.0), (40.0, 26.0), (32.5, 34.0), (12.0, 34.0)])

    # Crisp drop shadow beneath emblem for floating machined-metal presence
    emblem_shadow = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    sh_draw = ImageDraw.Draw(emblem_shadow)
    sh_off_y = 14 * s
    sh_draw.polygon([(x, y + sh_off_y) for (x, y) in upper_bar], fill=(0, 0, 0, 150))
    sh_draw.polygon([(x, y + sh_off_y) for (x, y) in lower_bar], fill=(0, 0, 0, 150))
    emblem_shadow = emblem_shadow.filter(ImageFilter.GaussianBlur(radius=16 * s))
    canvas = Image.alpha_composite(canvas, emblem_shadow)

    # Subtle outer Volt Yellow micro-glow behind emblem (very restrained)
    emblem_glow = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    gl_draw = ImageDraw.Draw(emblem_glow)
    gl_draw.polygon(upper_bar, fill=(255, 230, 0, 42))
    gl_draw.polygon(lower_bar, fill=(255, 230, 0, 42))
    emblem_glow = emblem_glow.filter(ImageFilter.GaussianBlur(radius=22 * s))
    glow_clipped = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    glow_clipped.paste(emblem_glow, (0, 0), body_mask)
    canvas = Image.alpha_composite(canvas, glow_clipped)

    # Crisp Volt Yellow (#FFE600) fill with very subtle anodized top-to-bottom sheen
    emblem_mask = Image.new("L", (CANVAS, CANVAS), 0)
    em_draw = ImageDraw.Draw(emblem_mask)
    em_draw.polygon(upper_bar, fill=255)
    em_draw.polygon(lower_bar, fill=255)

    # Pure vibrant Endfield Volt Yellow (#FFF04A top glint -> #FFE600 core -> #F0D400 lower edge)
    emblem_grad = Image.new("RGBA", (1, CANVAS))
    eg_px = emblem_grad.load()
    y_top = int(upper_bar[0][1])
    y_bot = int(lower_bar[2][1])
    span = max(1, y_bot - y_top)
    for y in range(CANVAS):
        t = max(0.0, min(1.0, (y - y_top) / span))
        if t < 0.35:
            k = t / 0.35
            r = 255
            g = int(round(241 + (230 - 241) * k))
            b = int(round(68 + (0 - 68) * k))
        else:
            k = (t - 0.35) / 0.65
            r = int(round(255 + (242 - 255) * k))
            g = int(round(230 + (214 - 230) * k))
            b = 0
        eg_px[0, y] = (r, g, b, 255)
    emblem_fill = emblem_grad.resize((CANVAS, CANVAS), Image.Resampling.NEAREST)
    canvas.paste(emblem_fill, (0, 0), emblem_mask)

    # Downscale 2048x2048 -> 1024x1024 master via LANCZOS
    return canvas.resize((MASTER_SIZE, MASTER_SIZE), Image.Resampling.LANCZOS)


def _encode_ico_dib(img: Image.Image) -> bytes:
    """Encode an RGBA image as a 32-bit BGRA ICO DIB payload + 1-bit AND mask."""
    rgba = img.convert("RGBA")
    w, h = rgba.size
    pixels = rgba.tobytes()

    # XOR bitmap: bottom-up 32-bit BGRA
    xor_rows = bytearray()
    and_stride = ((w + 31) // 32) * 4
    and_rows = bytearray()

    for y in range(h - 1, -1, -1):
        row_start = y * w * 4
        and_row = bytearray(and_stride)
        for x in range(w):
            i = row_start + x * 4
            r, g, b, a = pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]
            xor_rows.extend((b, g, r, a))
            if a < 16:
                and_row[x // 8] |= 0x80 >> (x % 8)
        and_rows.extend(and_row)

    bih = struct.pack(
        "<IiiHHIIiiII",
        40,                       # biSize
        w,                        # biWidth
        h * 2,                    # biHeight (XOR + AND)
        1,                        # biPlanes
        32,                       # biBitCount
        0,                        # biCompression (BI_RGB)
        len(xor_rows) + len(and_rows),  # biSizeImage
        0,                        # biXPelsPerMeter
        0,                        # biYPelsPerMeter
        0,                        # biClrUsed
        0,                        # biClrImportant
    )
    return bih + bytes(xor_rows) + bytes(and_rows)


def _encode_ico_png(img: Image.Image) -> bytes:
    buf = io.BytesIO()
    img.convert("RGBA").save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def save_multi_size_ico(master: Image.Image, output_path: Path, sizes: tuple[int, ...] = SIZES) -> None:
    """Write a standards-compliant multi-resolution Windows .ico file.

    Uses 32-bit BGRA DIB for <=128px (maximum Win32/WPF/Explorer compatibility)
    and compressed PNG for 256px (Windows Vista+ standard).
    """
    frames: list[tuple[int, bytes]] = []
    for sz in sizes:
        resized = master.resize((sz, sz), Image.Resampling.LANCZOS)
        payload = _encode_ico_png(resized) if sz >= 256 else _encode_ico_dib(resized)
        frames.append((sz, payload))

    output_path.parent.mkdir(parents=True, exist_ok=True)
    header = struct.pack("<HHH", 0, 1, len(frames))
    offset = 6 + 16 * len(frames)
    entries = bytearray()
    blobs = bytearray()

    for sz, payload in frames:
        dim = 0 if sz >= 256 else sz
        entries.extend(
            struct.pack(
                "<BBBBHHII",
                dim,            # bWidth (0 means 256)
                dim,            # bHeight (0 means 256)
                0,              # bColorCount
                0,              # bReserved
                1,              # wPlanes
                32,             # wBitCount
                len(payload),   # dwBytesInRes
                offset,         # dwImageOffset
            )
        )
        blobs.extend(payload)
        offset += len(payload)

    output_path.write_bytes(header + bytes(entries) + bytes(blobs))


def _make_checkerboard(w: int, h: int, c1: tuple[int, int, int], c2: tuple[int, int, int], tile: int = 16) -> Image.Image:
    img = Image.new("RGBA", (w, h))
    draw = ImageDraw.Draw(img)
    for y in range(0, h, tile):
        for x in range(0, w, tile):
            col = c1 if ((x // tile + y // tile) % 2 == 0) else c2
            draw.rectangle([x, y, x + tile - 1, y + tile - 1], fill=(*col, 255))
    return img


def save_preview_sheet(master: Image.Image, preview_path: Path) -> None:
    """Render a side-by-side dark & light checkerboard preview sheet (256 + 64 + 48 + 32 + 16)."""
    panel_w, panel_h = 420, 360
    sheet = Image.new("RGBA", (panel_w * 2, panel_h), (24, 24, 28, 255))

    dark_bg = _make_checkerboard(panel_w, panel_h, (24, 27, 34), (34, 38, 48), tile=16)
    light_bg = _make_checkerboard(panel_w, panel_h, (226, 230, 236), (244, 246, 250), tile=16)

    for idx, bg in enumerate((dark_bg, light_bg)):
        # 256x256 main preview
        icon256 = master.resize((256, 256), Image.Resampling.LANCZOS)
        bg.alpha_composite(icon256, (28, 52))

        # Stacked 64, 48, 32, 16 column on the right
        y_cursor = 52
        for sz in (64, 48, 32, 16):
            ico = master.resize((sz, sz), Image.Resampling.LANCZOS)
            bg.alpha_composite(ico, (316, y_cursor))
            y_cursor += sz + 22

        sheet.paste(bg, (idx * panel_w, 0))

    preview_path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(preview_path, format="PNG")


def main() -> int:
    repo_root = Path(__file__).resolve().parents[2]
    default_ico = repo_root / "ef-server" / "src" / "Endfield.Launcher" / "Assets" / "endfield-launcher.ico"

    parser = argparse.ArgumentParser(description="Generate Endfield Industries multi-size .ico")
    parser.add_argument("--output", type=Path, default=default_ico, help="Output .ico path")
    parser.add_argument("--preview", type=Path, default=None, help="Optional preview PNG path")
    args = parser.parse_args()

    master = render_master_1024()
    save_multi_size_ico(master, args.output)
    print(f"[ok] Generated {args.output} ({args.output.stat().st_size:,} bytes, sizes={list(SIZES)})")

    if args.preview is not None:
        save_preview_sheet(master, args.preview)
        print(f"[ok] Saved preview sheet to {args.preview}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
