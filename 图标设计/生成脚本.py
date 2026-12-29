# -*- coding: utf-8 -*-
"""PurePic 备用图标（浅底橙框·分格式系列）生成脚本。
每种格式单独一枚图标；运行后在本文件夹重新生成 ICO、PNG 系列与总览图。
"""
import os, shutil
from PIL import Image, ImageDraw, ImageFont, ImageChops

OUT = os.path.dirname(os.path.abspath(__file__))
ICO_DIR = os.path.join(OUT, "ICO")
PNG_DIR = os.path.join(OUT, "PNG")
if os.path.isdir(ICO_DIR):
    shutil.rmtree(ICO_DIR)
if os.path.isdir(PNG_DIR):
    shutil.rmtree(PNG_DIR)
os.makedirs(ICO_DIR, exist_ok=True)
os.makedirs(PNG_DIR, exist_ok=True)

FORMATS = ["JPG", "PNG", "GIF", "BMP", "TIFF", "PSD", "WEBP", "AVIF", "HEIC"]
S = 4
N = 256
W = N * S

def sc(x):
    return int(round(x * S))

def make_icon(label):
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    # 1) 浅色暖白圆角方底
    bbox = (sc(8), sc(8), sc(248), sc(248))
    rad = sc(54)
    d.rounded_rectangle(bbox, radius=rad, fill=(255, 252, 245, 255))

    # 橙色渐变：顶 #FFC552 -> 底 #F07E0F
    grad = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grad)
    for y in range(W):
        t = y / (W - 1)
        gd.line([(0, y), (W, y)], fill=(int(255 * (1 - t) + 240 * t), int(197 * (1 - t) + 126 * t), int(82 * (1 - t) + 15 * t), 255))

    # 圆角方形粗描边
    outer = Image.new("L", (W, W), 0)
    ImageDraw.Draw(outer).rounded_rectangle(bbox, radius=rad, fill=255)
    inner = Image.new("L", (W, W), 0)
    ins = sc(19)
    ImageDraw.Draw(inner).rounded_rectangle((sc(8) + ins, sc(8) + ins, sc(248) - ins, sc(248) - ins), radius=rad - ins, fill=255)
    ring = ImageChops.subtract(outer, inner)
    img.paste(grad, (0, 0), ring)

    # 2) 橙色实色照片卡，暖白镂空太阳与双峰
    card_box = (sc(57), sc(44), sc(199), sc(166))
    card_mask = Image.new("L", (W, W), 0)
    ImageDraw.Draw(card_mask).rounded_rectangle(card_box, radius=sc(25), fill=255)
    img.paste(grad, (0, 0), card_mask)
    cut = Image.new("L", (W, W), 0)
    cd = ImageDraw.Draw(cut)
    cd.ellipse((sc(84), sc(63), sc(118), sc(97)), fill=255)
    cd.polygon([(sc(56), sc(170)), (sc(112), sc(95)), (sc(152), sc(170))], fill=255)
    cd.polygon([(sc(126), sc(170)), (sc(160), sc(114)), (sc(203), sc(170))], fill=255)
    cut = ImageChops.multiply(cut, card_mask)
    img.paste((255, 252, 245, 255), (0, 0), cut)

    # 3) 底部居中单一格式字样：Arial Black 粗体，暖白描边 + 深橙填充
    fs = 34 if len(label) <= 3 else 28
    font = ImageFont.truetype(r"C:\Windows\Fonts\ariblk.ttf", sc(fs))
    sw = sc(3.0)
    b = d.textbbox((0, 0), label, font=font, stroke_width=sw)
    tw, th = b[2] - b[0], b[3] - b[1]
    x = sc(128) - tw / 2 - b[0]
    y = sc(205) - th / 2 - b[1]
    d.text((x, y), label, font=font, fill=(255, 252, 245, 255), stroke_width=sw, stroke_fill=(255, 252, 245, 255))
    d.text((x, y), label, font=font, fill=(178, 66, 0, 255))
    return img

SIZES = [256, 128, 64, 48, 40, 32, 24, 20, 16]
count = 0
icons = {}
for fmt in FORMATS:
    img = make_icon(fmt)
    out256 = img.resize((256, 256), Image.LANCZOS)
    icons[fmt] = out256
    out256.save(os.path.join(ICO_DIR, fmt + ".ico"), format="ICO", sizes=[(s, s) for s in SIZES])
    fdir = os.path.join(PNG_DIR, fmt)
    os.makedirs(fdir, exist_ok=True)
    img.resize((512, 512), Image.LANCZOS).save(os.path.join(fdir, fmt + "-512.png"))
    for sz in SIZES:
        out256.resize((sz, sz), Image.LANCZOS).save(os.path.join(fdir, f"{fmt}-{sz}.png"))
    count += 1

# 3×3 总览图（浅色卡片底，每格 200×220）
cols, rows, cw, ch = 3, 3, 200, 220
sheet = Image.new("RGB", (cols * cw, rows * ch), (245, 245, 245))
sd = ImageDraw.Draw(sheet)
lf = ImageFont.truetype(r"C:\Windows\Fonts\msyhbd.ttc", 18)
for i, fmt in enumerate(FORMATS):
    cx = (i % cols) * cw
    cy = (i // cols) * ch
    icon = icons[fmt].resize((128, 128), Image.LANCZOS)
    sheet.paste(icon, (cx + (cw - 128) // 2, cy + 26), icon)
    tb = sd.textbbox((0, 0), fmt, font=lf)
    sd.text((cx + (cw - (tb[2] - tb[0])) / 2 - tb[0], cy + 168), fmt, font=lf, fill=(70, 48, 20))
sheet.save(os.path.join(OUT, "各格式图标总览.png"))

# 小尺寸行预览：每格式 64 / 48 / 32 / 16 px，深底与浅底各一行
row_h = 72
small = Image.new("RGB", (len(FORMATS) * 180, row_h * 2), (24, 26, 31))
sd = ImageDraw.Draw(small)
sd.rectangle((0, row_h, small.width, row_h * 2), fill=(245, 245, 245))
for i, fmt in enumerate(FORMATS):
    x = i * 180 + 14
    for sz in (64, 48, 32, 16):
        im = icons[fmt].resize((sz, sz), Image.LANCZOS)
        # 深底行垂直居中
        small.paste(im, (x, (row_h - sz) // 2), im)
        # 浅底行
        small.paste(im, (x, row_h + (row_h - sz) // 2), im)
        x += sz + 8
small.save(os.path.join(OUT, "各格式图标-小尺寸预览.png"))
print("generated", count, "formats")
