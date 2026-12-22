# Draws NOVA's icon: a luminous cyan orbital ring framing a sharp geometric starburst core. Needs Pillow. Writes assets/nova.ico.
import math, os
from PIL import Image, ImageDraw, ImageFilter

N = 1024
C = N / 2
im = Image.new('RGBA', (N, N), (0, 0, 0, 0))
d = ImageDraw.Draw(im)

# Deep obsidian disc with dual cyan rim
d.ellipse((28, 28, N - 28, N - 28), fill=(6, 12, 22, 255))
d.ellipse((44, 44, N - 44, N - 44), outline=(38, 152, 255, 255), width=26)
d.ellipse((98, 98, N - 98, N - 98), outline=(90, 210, 255, 110), width=10)

# Nine precision orbital leaves around the core
leaves = Image.new('RGBA', (N, N), (0, 0, 0, 0))
l = ImageDraw.Draw(leaves)
for k in range(12):
    a = k * 2 * math.pi / 12
    t0 = a - 0.14
    t1 = a + 0.14
    r_in = 225
    r_out = 365 if k % 3 == 0 else 310
    p1 = (C + r_in * math.cos(t0), C + r_in * math.sin(t0))
    p2 = (C + r_out * math.cos(a), C + r_out * math.sin(a))
    p3 = (C + r_in * math.cos(t1), C + r_in * math.sin(t1))
    col = (110, 222, 255, 235) if k % 3 == 0 else (36, 130, 225, 195)
    l.polygon([p1, p2, p3], fill=col)
im.alpha_composite(leaves)

# Outer atmospheric glow
glow = Image.new('RGBA', (N, N), (0, 0, 0, 0))
g = ImageDraw.Draw(glow)
g.ellipse((C - 175, C - 175, C + 175, C + 175), fill=(72, 198, 255, 255))
im.alpha_composite(glow.filter(ImageFilter.GaussianBlur(58)))

# Sharp 4-point NOVA star core
star = Image.new('RGBA', (N, N), (0, 0, 0, 0))
sd = ImageDraw.Draw(star)
pts = []
for i in range(8):
    ang = i * math.pi / 4 - math.pi / 2
    r = 215 if i % 2 == 0 else 66
    pts.append((C + r * math.cos(ang), C + r * math.sin(ang)))
sd.polygon(pts, fill=(234, 249, 255, 255))
sd.ellipse((C - 56, C - 56, C + 56, C + 56), fill=(255, 255, 255, 255))
im.alpha_composite(star)

out = os.path.join(os.path.dirname(__file__), '..', 'assets', 'nova.ico')
sizes = [256, 128, 64, 48, 32, 24, 16]
im.resize((256, 256), Image.LANCZOS).save(out, sizes=[(s, s) for s in sizes])
print('wrote', os.path.abspath(out))
