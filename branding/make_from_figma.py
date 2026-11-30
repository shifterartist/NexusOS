"""Build Nexus OS brand assets from the user's Figma exports (figma/icon_1024.png, horizontal.png, mark_white.png)."""
import sys
from PIL import Image, ImageDraw

d = sys.argv[1]
icon = Image.open(f'{d}/figma/icon_1024.png').convert('RGBA')
icon.resize((256, 256), Image.LANCZOS).save(f'{d}/out/applogo.png')
icon.save(f'{d}/out/applogo.ico', sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])

mark = Image.open(f'{d}/figma/mark_white.png').convert('RGBA')
# square canvas for the clean mark (used on dark backgrounds)
side = max(mark.size)
sq = Image.new('RGBA', (int(side * 1.2), int(side * 1.2)), (0, 0, 0, 0))
sq.alpha_composite(mark, ((sq.width - mark.width) // 2, (sq.height - mark.height) // 2))
sq.resize((256, 256), Image.LANCZOS).save(f'{d}/out/applogo_clean.png')

horiz = Image.open(f'{d}/figma/horizontal.png').convert('RGBA')
horiz.save(f'{d}/out/applogo_full.png')

# Splash 684x354, drawn at 2x: dark gradient + horizontal white logo centered.
W, H = 684 * 2, 354 * 2
sp = Image.new('RGBA', (W, H))
dr = ImageDraw.Draw(sp)
top, bottom = (27, 35, 51), (12, 13, 17)
for y in range(H):
    t = y / (H - 1)
    dr.line([(0, y), (W, y)], fill=tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,))
lw = int(W * 0.72)
logo = horiz.resize((lw, int(horiz.height * lw / horiz.width)), Image.LANCZOS)
sp.alpha_composite(logo, ((W - logo.width) // 2, (H - logo.height) // 2))
sp.resize((684, 354), Image.LANCZOS).save(f'{d}/out/SplashScreen.png')
print('ok', icon.size, mark.size, horiz.size)
