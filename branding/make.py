import sys, math
from PIL import Image, ImageDraw, ImageFilter, ImageFont
S = 1024  # work at 4x, downsample

def gradient(w, h, top, bottom):
    im = Image.new('RGBA', (w, h))
    d = ImageDraw.Draw(im)
    for y in range(h):
        t = y / (h - 1)
        c = tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,)
        d.line([(0, y), (w, y)], fill=c)
    return im

def mark(size, color=(255, 255, 255, 255), glow=True):
    """N made of three nodes: bottom-left -> top-left -> bottom-right -> top-right."""
    im = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    m = size * 0.27
    pts = [(m, size - m), (m, m), (size - m, size - m), (size - m, m)]
    w = int(size * 0.075)
    for a, b in zip(pts, pts[1:]):
        d.line([a, b], fill=color, width=w)
    r = size * 0.072
    for i, (x, y) in enumerate(pts):
        rr = r * (1.25 if i in (1, 2) else 1.0)
        d.ellipse([x - rr, y - rr, x + rr, y + rr], fill=color)
    if glow:
        g = Image.new('RGBA', (size, size), (0, 0, 0, 0))
        gd = ImageDraw.Draw(g)
        for a, b in zip(pts, pts[1:]):
            gd.line([a, b], fill=(45, 140, 255, 200), width=int(w * 2.2))
        g = g.filter(ImageFilter.GaussianBlur(size * 0.035))
        g.alpha_composite(im)
        im = g
    return im

def rounded_mask(size, radius):
    m = Image.new('L', (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius=radius, fill=255)
    return m

def app_icon():
    bg = gradient(S, S, (27, 35, 51), (12, 13, 17))
    bg.alpha_composite(mark(S))
    out = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    out.paste(bg, (0, 0), rounded_mask(S, int(S * 0.22)))
    return out

out_dir = sys.argv[1]
icon = app_icon()
icon.resize((256, 256), Image.LANCZOS).save(f'{out_dir}/applogo.png')
icon.save(f'{out_dir}/applogo.ico', sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
mark(S, glow=False).resize((256, 256), Image.LANCZOS).save(f'{out_dir}/applogo_clean.png')

# Splash 684x354 (same size as the original), rendered at 2x.
W, H = 684 * 2, 354 * 2
sp = gradient(W, H, (27, 35, 51), (12, 13, 17))
logo = icon.resize((300, 300), Image.LANCZOS)
sp.alpha_composite(logo, (150, (H - 300) // 2))
font = ImageFont.truetype(sys.argv[2], 150)
d = ImageDraw.Draw(sp)
d.text((500, H // 2), 'Nexus OS', font=font, fill=(255, 255, 255, 255), anchor='lm')
sp = sp.resize((684, 354), Image.LANCZOS)
mask = rounded_mask(684, 24).resize((684, 354)) if False else None
sp.save(f'{out_dir}/SplashScreen.png')

# Full logo (mark + wordmark) for menus
full = Image.new('RGBA', (1400, 360), (0, 0, 0, 0))
full.alpha_composite(icon.resize((300, 300), Image.LANCZOS), (20, 30))
ImageDraw.Draw(full).text((380, 180), 'Nexus OS', font=font, fill=(255, 255, 255, 255), anchor='lm')
full.save(f'{out_dir}/applogo_full.png')
print('ok')
