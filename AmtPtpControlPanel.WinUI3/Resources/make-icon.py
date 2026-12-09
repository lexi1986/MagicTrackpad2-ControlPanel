"""Draws a silver Magic Trackpad 2, seen slightly from the front, as a multi-size .ico.

Every size is drawn on its own pixel grid (8x supersampled, then reduced), so
the outline stays crisp at 16 px instead of being a scaled-down large image.
"""
import sys
from PIL import Image, ImageDraw, ImageFilter, ImageChops

SS = 8
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(len(a)))


def perspective_coeffs(dst, src):
    # Coefficients for Image.transform(PERSPECTIVE): maps output (dst) points to input (src).
    m = []
    for (x, y), (u, v) in zip(dst, src):
        m.append([x, y, 1, 0, 0, 0, -u * x, -u * y])
        m.append([0, 0, 0, x, y, 1, -v * x, -v * y])
    b = [c for p in src for c in p]
    return solve(m, b)


def solve(a, b):
    # Gaussian elimination with partial pivoting (8 x 8).
    n = len(b)
    a = [row[:] + [b[i]] for i, row in enumerate(a)]
    for col in range(n):
        piv = max(range(col, n), key=lambda r: abs(a[r][col]))
        a[col], a[piv] = a[piv], a[col]
        for r in range(n):
            if r != col:
                f = a[r][col] / a[col][col]
                for c in range(col, n + 1):
                    a[r][c] -= f * a[col][c]
    return [a[i][n] / a[i][i] for i in range(n)]


def vertical_gradient(S, top, bottom, y0, y1):
    g = Image.new('RGBA', (S, S))
    d = ImageDraw.Draw(g)
    for y in range(S):
        t = min(1, max(0, (y - y0) / max(1, y1 - y0)))
        d.line([(0, y), (S, y)], fill=lerp(top, bottom, t) + (255,))
    return g


def render(size):
    S = size * SS
    small = size <= 24

    # Flat pad (top surface), drawn on the full canvas, later tilted.
    fw, fh = S, round(S * 115 / 160)
    fx0, fy0 = 0, (S - fh) // 2
    flat_box = [fx0, fy0, fx0 + fw - 1, fy0 + fh - 1]
    radius = max(2 * SS, round(fw * 0.075))

    fmask = Image.new('L', (S, S), 0)
    ImageDraw.Draw(fmask).rounded_rectangle(flat_box, radius, fill=255)

    # Glass: light silver, brighter at the back, with a diagonal gradient.
    gx = Image.linear_gradient('L').transpose(Image.Transpose.TRANSPOSE).resize((S, S))
    gy = Image.new('L', (S, S), 0)
    gy.paste(Image.linear_gradient('L').resize((S, fh)), (0, fy0))
    t = Image.blend(gx, gy, 0.45)
    c0, c1 = (253, 253, 254), (200, 202, 208)
    bands = [t.point([round(c0[i] + (c1[i] - c0[i]) * (v / 255) ** 1.2) for v in range(256)]) for i in range(3)]
    surf = Image.merge('RGBA', bands + [Image.new('L', (S, S), 255)])

    # Fine outline so the pad stands out on a light taskbar.
    rim_w = SS if size <= 48 else round(size * 0.012 * SS)
    inner = Image.new('L', (S, S), 0)
    ImageDraw.Draw(inner).rounded_rectangle(
        [flat_box[0] + rim_w, flat_box[1] + rim_w, flat_box[2] - rim_w, flat_box[3] - rim_w],
        max(SS, radius - rim_w), fill=255)
    rim_only = ImageChops.subtract(fmask, inner)
    rim = Image.new('RGBA', (S, S), (150, 152, 158, 255))
    rim.putalpha(rim_only)

    # Sheen: light falling on the glass from the upper left.
    if size >= 20:
        sheen = Image.new('L', (S, S), 0)
        ImageDraw.Draw(sheen).polygon(
            [(fx0, fy0), (fx0 + fw * 0.58, fy0), (fx0 + fw * 0.26, fy0 + fh), (fx0, fy0 + fh)], fill=80)
        sheen = sheen.filter(ImageFilter.GaussianBlur(size * 0.07 * SS))
        white = Image.new('RGBA', (S, S), (255, 255, 255, 255))
        white.putalpha(ImageChops.multiply(sheen, inner))
        surf = Image.alpha_composite(surf, white)

    surf.putalpha(fmask)
    surf = Image.alpha_composite(surf, rim)

    # Tilt: the back edge is a bit narrower, the pad a bit flatter.
    total_h = S * (0.70 if small else 0.66)
    edge_h = max(2 * SS if size <= 20 else 2 * SS, round(S * 0.075))
    top_h = total_h - edge_h
    ty0 = (S - total_h) / 2 - (S * 0.02 if size >= 32 else 0)
    inset = S * 0.065
    dst = [(inset, ty0), (S - inset, ty0), (S, ty0 + top_h), (0, ty0 + top_h)]
    src = [(fx0, fy0), (fx0 + fw, fy0), (fx0 + fw, fy0 + fh), (fx0, fy0 + fh)]
    coeffs = perspective_coeffs(dst, src)
    top = surf.transform((S, S), Image.PERSPECTIVE, coeffs, Image.BICUBIC)
    top_mask = top.getchannel('A')

    # Front edge: the aluminium side, the pad's outline pushed down.
    edge_mask = Image.new('L', (S, S), 0)
    for dy in range(0, edge_h + 1, max(1, SS // 2)):
        edge_mask = ImageChops.lighter(edge_mask, ImageChops.offset(top_mask, 0, dy))
    edge = vertical_gradient(S, (178, 180, 186), (118, 120, 127), ty0 + top_h - S * 0.05, ty0 + top_h + edge_h)
    edge.putalpha(edge_mask)

    img = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    if size >= 32:
        sh = edge_mask.filter(ImageFilter.GaussianBlur(size * 0.045 * SS))
        sh = ImageChops.offset(sh, 0, round(size * 0.03 * SS)).point(lambda v: v * 0.45)
        shadow = Image.new('RGBA', (S, S), (0, 0, 0, 255))
        shadow.putalpha(sh)
        img = Image.alpha_composite(img, shadow)
    img = Image.alpha_composite(img, edge)
    img = Image.alpha_composite(img, top)

    return img.resize((size, size), Image.LANCZOS)


def main(out_ico, preview):
    images = [render(s) for s in SIZES]
    images[-1].save(out_ico, format='ICO', sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    # Large picture for the connect card.
    images[-1].save(out_ico[:-4] + '.png')

    # Preview: each tray size enlarged (nearest) and at 1:1, on a dark and a light taskbar color.
    scale = 6
    cols = [16, 20, 24, 32, 48]
    cell = 48 * scale + 20
    sheet = Image.new('RGBA', (cell * len(cols), cell * 2 + 300), (255, 255, 255, 255))
    for row, bg in enumerate([(32, 32, 32, 255), (243, 243, 243, 255)]):
        for c, s in enumerate(cols):
            tile = Image.new('RGBA', (cell, cell), bg)
            im = images[SIZES.index(s)]
            tile.alpha_composite(im.resize((s * scale, s * scale), Image.NEAREST), (10, 10))
            tile.alpha_composite(im, (cell - s - 10, cell - s - 10))
            sheet.alpha_composite(tile, (c * cell, row * cell))
    sheet.alpha_composite(images[-1], (10, cell * 2 + 22))
    sheet.save(preview)


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
