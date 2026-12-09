"""Draws the large wizard image of the installer: the silver trackpad from the app icon on a
light gradient, in every size Inno Setup picks from per DPI. Needs Pillow.

    python installer/make-wizard-image.py
"""
import importlib.util
import os

from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ICON_SCRIPT = os.path.join(HERE, '..', 'AmtPtpControlPanel.WinUI3', 'Resources', 'make-icon.py')
OUT = os.path.join(HERE, 'images')

# WizardStyle=modern sizes, 100% to 250%.
SIZES = [(164, 314), (192, 386), (246, 459), (273, 556), (328, 604), (355, 700), (410, 797)]

TOP = (246, 248, 251)
BOTTOM = (226, 231, 238)


def load_icon_renderer():
    spec = importlib.util.spec_from_file_location('make_icon', ICON_SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.render


def background(w, h):
    img = Image.new('RGB', (w, h))
    px = img.load()
    for y in range(h):
        t = y / (h - 1)
        c = tuple(round(TOP[i] + (BOTTOM[i] - TOP[i]) * t) for i in range(3))
        for x in range(w):
            px[x, y] = c
    return img.convert('RGBA')


def make(render, w, h):
    img = background(w, h)
    pad = round(w * 0.80)
    trackpad = render(pad)
    # The icon's own shadow is cut off at the sides of its square canvas, which shows as a
    # box here. Keep only the trackpad itself (shadow alpha stays under ~115) and draw a
    # wider shadow below instead.
    alpha = trackpad.getchannel('A').point(lambda a: max(0, min(255, (a - 150) * 255 // 100)))
    trackpad.putalpha(alpha)
    x = (w - pad) // 2
    y = round(h * 0.42 - pad / 2)

    # Soft contact shadow under the trackpad.
    shadow = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(shadow)
    sy = y + round(pad * 0.74)
    d.ellipse([x + pad * 0.10, sy, x + pad * 0.90, sy + pad * 0.10], fill=(40, 50, 70, 90))
    shadow = shadow.filter(ImageFilter.GaussianBlur(max(2, w * 0.035)))
    img = Image.alpha_composite(img, shadow)

    img.alpha_composite(trackpad, (x, y))
    return img.convert('RGB')


def main():
    os.makedirs(OUT, exist_ok=True)
    render = load_icon_renderer()
    for w, h in SIZES:
        make(render, w, h).save(os.path.join(OUT, f'wizard-{w}x{h}.bmp'))
    print('ok')


if __name__ == '__main__':
    main()
