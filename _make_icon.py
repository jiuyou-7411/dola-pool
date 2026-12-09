from PIL import Image, ImageDraw

GREEN = (47, 179, 131, 255)
LIGHT = (95, 214, 166, 255)


def tile(S):
    top, bot = (7, 19, 14), (17, 46, 35)
    grad = Image.new("RGB", (1, S))
    gd = ImageDraw.Draw(grad)
    for y in range(S):
        t = y / (S - 1)
        gd.point((0, y), fill=(
            int(top[0] + (bot[0] - top[0]) * t),
            int(top[1] + (bot[1] - top[1]) * t),
            int(top[2] + (bot[2] - top[2]) * t)))
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, S - 1, S - 1], radius=int(S * 0.22), fill=255)
    img.paste(grad.resize((S, S), Image.LANCZOS), (0, 0), mask)
    d = ImageDraw.Draw(img)
    inset = S * 0.012
    d.rounded_rectangle([inset, inset, S - 1 - inset, S - 1 - inset],
                        radius=int(S * 0.21), outline=(47, 179, 131, 60),
                        width=max(1, int(S * 0.006)))
    return img, d


def draw_d(img, d, S, ratio, weight, dx=0.0, dy=0.0):
    g = S * ratio
    ox = (S - g) / 2 + g * dx
    oy = (S - g) / 2 + g * dy
    k = g / 24.0
    X = lambda v: ox + v * k
    Y = lambda v: oy + v * k
    cx, cy, r = X(10.0), Y(15.0), 6.3 * k
    w = max(1, int(round(weight * k)))
    d.ellipse([cx - r, cy - r, cx + r, cy + r], outline=GREEN, width=w)
    d.rounded_rectangle([X(16.0), Y(3.0), X(19.6), Y(21.3)],
                        radius=1.8 * k, fill=GREEN)
    return img


sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
frames = []
for s in sizes:
    S = s * 16
    im, dr = tile(S)
    if s <= 32:
        im = draw_d(im, dr, S, 0.80, 3.4, 0.03, 0.0)
    elif s <= 64:
        im = draw_d(im, dr, S, 0.74, 3.0, 0.03, 0.0)
    else:
        im = draw_d(im, dr, S, 0.68, 2.75, 0.03, 0.0)
    frames.append((s, im.resize((s, s), Image.LANCZOS)))

big = draw_d(*tile(2048)[:2], 2048, 0.68, 2.75, 0.03, 0.0)
big.save(r"assets\dola-pool-1024.png")
big.resize((512, 512), Image.LANCZOS).save(r"assets\dola-pool-512.png")

frames[-1][1].save(r"assets\dola-pool.ico", format="ICO",
                   sizes=[(s, s) for s, _ in frames])
for s, im in frames:
    im.save(rf"assets\preview-{s}.png")
print("ok", sizes)
