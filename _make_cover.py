# -*- coding: utf-8 -*-
# XmlAttrReorder 微信公众号封面生成（纯标准库 + ctypes GDI 文字蒙版，无第三方依赖）
import ctypes, struct, zlib
from ctypes import wintypes

gdi32 = ctypes.WinDLL('gdi32', use_last_error=True)
user32 = ctypes.WinDLL('user32', use_last_error=True)
user32.GetDC.restype = ctypes.c_void_p
user32.ReleaseDC.argtypes = [wintypes.HWND, ctypes.c_void_p]
gdi32.CreateCompatibleDC.restype = ctypes.c_void_p
gdi32.CreateCompatibleDC.argtypes = [ctypes.c_void_p]
gdi32.CreateFontW.restype = ctypes.c_void_p
gdi32.DeleteDC.argtypes = [ctypes.c_void_p]
gdi32.CreateDIBSection.restype = ctypes.c_void_p
gdi32.CreateDIBSection.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wintypes.UINT,
                                   ctypes.POINTER(ctypes.c_void_p), wintypes.HANDLE, wintypes.DWORD]
gdi32.SelectObject.restype = ctypes.c_void_p
gdi32.SelectObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
gdi32.DeleteObject.argtypes = [ctypes.c_void_p]
gdi32.SetBkMode.argtypes = [ctypes.c_void_p, ctypes.c_int]
gdi32.SetTextColor.argtypes = [ctypes.c_void_p, wintypes.COLORREF]
gdi32.GetTextExtentPoint32W.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR, ctypes.c_int, ctypes.c_void_p]
gdi32.TextOutW.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_int, wintypes.LPCWSTR, ctypes.c_int]

class BMIH(ctypes.Structure):
    _fields_ = [('biSize', wintypes.DWORD), ('biWidth', wintypes.LONG), ('biHeight', wintypes.LONG),
                ('biPlanes', wintypes.WORD), ('biBitCount', wintypes.WORD), ('biCompression', wintypes.DWORD),
                ('biSizeImage', wintypes.DWORD), ('biXPelsPerMeter', wintypes.LONG),
                ('biYPelsPerMeter', wintypes.LONG), ('biClrUsed', wintypes.DWORD), ('biClrImportant', wintypes.DWORD)]
class BITMAPINFO(ctypes.Structure):
    _fields_ = [('bmiHeader', BMIH), ('bmiColors', wintypes.DWORD)]
class SIZE(ctypes.Structure):
    _fields_ = [('cx', wintypes.LONG), ('cy', wintypes.LONG)]

hdc = user32.GetDC(None)

def render_text_mask(text, px, bold=True):
    """白底黑字独立渲染 → (alpha 蒙版 bytes, w, h)"""
    bmi = BITMAPINFO()
    bmi.bmiHeader.biSize = ctypes.sizeof(BMIH)
    bmi.bmiHeader.biWidth = 8
    bmi.bmiHeader.biHeight = -8
    bmi.bmiHeader.biPlanes = 1
    bmi.bmiHeader.biBitCount = 32
    ppv = ctypes.c_void_p()
    hbm0 = gdi32.CreateDIBSection(hdc, ctypes.byref(bmi), 0, ctypes.byref(ppv), None, 0)
    hmem0 = gdi32.CreateCompatibleDC(hdc)
    gdi32.SelectObject(hmem0, ctypes.c_void_p(hbm0))
    hfont0 = gdi32.CreateFontW(-px, 0, 0, 0, 700 if bold else 400, 0, 0, 0, 1, 0, 0, 4, 0, "Microsoft YaHei")
    gdi32.SelectObject(hmem0, ctypes.c_void_p(hfont0))
    sz = SIZE()
    gdi32.GetTextExtentPoint32W(hmem0, text, len(text), ctypes.byref(sz))
    gdi32.DeleteObject(ctypes.c_void_p(hfont0))
    gdi32.DeleteDC(hmem0); gdi32.DeleteObject(ctypes.c_void_p(hbm0))

    tw, th = sz.cx + 8, sz.cy + 8
    bmi.bmiHeader.biWidth = tw
    bmi.bmiHeader.biHeight = -th
    ppv = ctypes.c_void_p()
    hbm = gdi32.CreateDIBSection(hdc, ctypes.byref(bmi), 0, ctypes.byref(ppv), None, 0)
    hmem = gdi32.CreateCompatibleDC(hdc)
    gdi32.SelectObject(hmem, ctypes.c_void_p(hbm))
    ctypes.memmove(ppv, b'\xff' * (tw * th * 4), tw * th * 4)   # 白底
    hfont = gdi32.CreateFontW(-px, 0, 0, 0, 700 if bold else 400, 0, 0, 0, 1, 0, 0, 4, 0, "Microsoft YaHei")
    gdi32.SelectObject(hmem, ctypes.c_void_p(hfont))
    gdi32.SetBkMode(hmem, 1)
    gdi32.SetTextColor(hmem, 0)
    gdi32.TextOutW(hmem, 4, 4, text, len(text))
    bits = ctypes.string_at(ppv, tw * th * 4)
    gdi32.DeleteDC(hmem); gdi32.DeleteObject(ctypes.c_void_p(hbm))

    mask = bytearray(tw * th)
    for k in range(tw * th):
        b0 = k * 4
        lum = (bits[b0] + bits[b0+1] + bits[b0+2]) // 3
        mask[k] = 255 - lum
    return bytes(mask), tw, th

def overlay_mask(bg, BW, BH, mask, mw, mh, x, y, rgb, strength=1.0):
    for yy in range(mh):
        dy = y + yy
        if dy < 0 or dy >= BH: continue
        for xx in range(mw):
            dx = x + xx
            if dx < 0 or dx >= BW: continue
            a = mask[yy*mw + xx] / 255.0 * strength
            if a <= 0: continue
            di = (dy * BW + dx) * 4
            for k in range(3):
                bg[di+k] = int(bg[di+k] * (1-a) + rgb[k] * a)

def make_png(w_, h_, rgba):
    def chunk(tag, payload):
        return struct.pack('>I', len(payload)) + tag + payload + struct.pack('>I', zlib.crc32(tag + payload) & 0xFFFFFFFF)
    raw_ = b''.join(b'\x00' + rgba[y*w_*4:(y+1)*w_*4] for y in range(h_))
    ihdr = struct.pack('>IIBBBBB', w_, h_, 8, 6, 0, 0, 0)
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', ihdr) + chunk(b'IDAT', zlib.compress(raw_, 9)) + chunk(b'IEND', b'')

def gradient_bg(w, h, c_top, c_bot):
    bg = bytearray(w * h * 4)
    for y in range(h):
        t = y / (h - 1)
        c = tuple(int(c_top[i] + (c_bot[i]-c_top[i]) * t) for i in range(3))
        row = y * w * 4
        for x in range(w):
            i = row + x * 4
            bg[i], bg[i+1], bg[i+2], bg[i+3] = c[0], c[1], c[2], 255
    return bg

def draw_icon(buf, BW, ox, oy, size):
    """按 256 基准绘制工具图标后缩放到 size 贴到 (ox,oy)，含透明混合"""
    SS = 4; BASE = 256; S = BASE * SS
    ipx = bytearray(S * S * 4)
    ix0, iy0, ix1, iy1, ir = 8, 8, 248, 248, 56
    ic_top = (59, 130, 246); ic_bot = (29, 78, 216)
    for yy in range(int(iy0*SS), int(iy1*SS)+1):
        fy = (yy + 0.5) / SS
        t = (fy - iy0) / (iy1 - iy0)
        c = tuple(int(ic_top[i] + (ic_bot[i]-ic_top[i]) * t) for i in range(3))
        row = yy * S
        for xx in range(int(ix0*SS), int(ix1*SS)+1):
            fx = (xx + 0.5) / SS
            nx = min(max(fx, ix0+ir), ix1-ir); ny = min(max(fy, iy0+ir), iy1-ir)
            if (fx-nx)**2 + (fy-ny)**2 <= ir*ir:
                i = (row + xx) * 4
                ipx[i], ipx[i+1], ipx[i+2], ipx[i+3] = c[0], c[1], c[2], 255

    def seg_line(a, b, w, rgb):
        x1p, y1p = a; x2p, y2p = b
        rad = w / 2
        lo_x = max(0, int((min(x1p,x2p)-rad-1)*SS)); hi_x = min(S-1, int((max(x1p,x2p)+rad+1)*SS))
        lo_y = max(0, int((min(y1p,y2p)-rad-1)*SS)); hi_y = min(S-1, int((max(y1p,y2p)+rad+1)*SS))
        dx, dy = x2p-x1p, y2p-y1p
        L2 = dx*dx + dy*dy
        for yy in range(lo_y, hi_y+1):
            for xx in range(lo_x, hi_x+1):
                fx, fy = (xx+0.5)/SS, (yy+0.5)/SS
                t = ((fx-x1p)*dx + (fy-y1p)*dy) / L2
                t = 0 if t < 0 else (1 if t > 1 else t)
                qx, qy = x1p + t*dx, y1p + t*dy
                if (fx-qx)**2 + (fy-qy)**2 <= rad*rad:
                    i = (yy*S + xx) * 4
                    ipx[i], ipx[i+1], ipx[i+2], ipx[i+3] = rgb[0], rgb[1], rgb[2], 255

    def tri(p1, p2, p3, rgb):
        xs = [p1[0], p2[0], p3[0]]; ys = [p1[1], p2[1], p3[1]]
        lo_x = max(0, int((min(xs)-1)*SS)); hi_x = min(S-1, int((max(xs)+1)*SS))
        lo_y = max(0, int((min(ys)-1)*SS)); hi_y = min(S-1, int((max(ys)+1)*SS))
        ax, ay = p1; bx, by = p2; cx, cy = p3
        d = (by-cy)*(ax-cx) + (cx-bx)*(ay-cy)
        for yy in range(lo_y, hi_y+1):
            for xx in range(lo_x, hi_x+1):
                fx, fy = (xx+0.5)/SS, (yy+0.5)/SS
                l1 = ((by-cy)*(fx-cx) + (cx-bx)*(fy-cy)) / d
                l2 = ((cy-ay)*(fx-cx) + (ax-cx)*(fy-cy)) / d
                l3 = 1 - l1 - l2
                if l1 >= 0 and l2 >= 0 and l3 >= 0:
                    i = (yy*S + xx) * 4
                    ipx[i], ipx[i+1], ipx[i+2], ipx[i+3] = rgb[0], rgb[1], rgb[2], 255

    WHITE = (255, 255, 255); YELLOW = (251, 191, 36)
    seg_line((84, 74), (44, 128), 22, WHITE)
    seg_line((44, 128), (84, 182), 22, WHITE)
    seg_line((172, 74), (212, 128), 22, WHITE)
    seg_line((212, 128), (172, 182), 22, WHITE)
    seg_line((128, 100), (128, 156), 16, YELLOW)
    tri((108, 102), (148, 102), (128, 68), YELLOW)
    tri((108, 154), (148, 154), (128, 188), YELLOW)

    f = S // size
    for y in range(size):
        for x in range(size):
            r_ = g_ = b_ = a_ = 0
            for dy in range(f):
                base = ((y*f+dy) * S + x*f) * 4
                for dx in range(f):
                    i = base + dx*4
                    r_ += ipx[i]; g_ += ipx[i+1]; b_ += ipx[i+2]; a_ += ipx[i+3]
            k = f*f
            a = (a_//k) / 255.0
            if a <= 0: continue
            di = ((oy+y) * BW + (ox+x)) * 4
            for j, v in enumerate((r_//k, g_//k, b_//k)):
                buf[di+j] = int(buf[di+j] * (1-a) + v * a)
            buf[di+3] = 255

# ================= 2.35:1 封面（900x383）=================
BW, BH = 900, 383
bg = gradient_bg(BW, BH, (22, 41, 96), (8, 18, 52))

# 水印 </>（右上，低透明）
m, mw, mh = render_text_mask("</>", 180, bold=True)
overlay_mask(bg, BW, BH, m, mw, mh, 640, -34, (255, 255, 255), 0.08)

# 图标
draw_icon(bg, BW, 44, (BH-160)//2, 160)

# 主标题 + 黄色装饰条
m, mw, mh = render_text_mask("XML 属性顺序重排", 60, bold=True)
overlay_mask(bg, BW, BH, m, mw, mh, 248, 84, (255, 255, 255))
for yy in range(172, 179):
    for xx in range(250, 366):
        i = (yy * BW + xx) * 4
        bg[i], bg[i+1], bg[i+2], bg[i+3] = 251, 191, 36, 255

# 副标题两行
m, mw, mh = render_text_mask("按模板统一属性顺序 · 只动顺序 · 其它原样", 26, bold=False)
overlay_mask(bg, BW, BH, m, mw, mh, 250, 204, (169, 199, 255))
m, mw, mh = render_text_mask("commpara 多形态合并 · ld/ln/doName 锚定 · 注释内标签重排", 20, bold=False)
overlay_mask(bg, BW, BH, m, mw, mh, 250, 260, (110, 138, 205))

# 落款（图标正下方）
m, mw, mh = render_text_mask("XmlAttrReorder", 20, bold=True)
overlay_mask(bg, BW, BH, m, mw, mh, 44, 300, (255, 255, 255), 0.6)

open(r'D:\WORKSPACE\tool\XmlAttrReorder\_cover_235.png', 'wb').write(make_png(BW, BH, bytes(bg)))

# ================= 1:1 方图（500x500）=================
SQW = 500
sq = gradient_bg(SQW, SQW, (22, 41, 96), (8, 18, 52))
draw_icon(sq, SQW, (SQW-200)//2, 34, 200)

m, mw, mh = render_text_mask("XML 属性顺序重排", 46, bold=True)
tw = mw - 8
overlay_mask(sq, SQW, SQW, m, mw, mh, (SQW-tw)//2, 274, (255, 255, 255))

for yy in range(356, 362):
    for xx in range((SQW-120)//2, (SQW-120)//2+120):
        i = (yy * SQW + xx) * 4
        sq[i], sq[i+1], sq[i+2], sq[i+3] = 251, 191, 36, 255

m, mw, mh = render_text_mask("XmlAttrReorder", 22, bold=False)
tw = mw - 8
overlay_mask(sq, SQW, SQW, m, mw, mh, (SQW-tw)//2, 380, (150, 180, 245), 0.85)

open(r'D:\WORKSPACE\tool\XmlAttrReorder\_cover_1x1.png', 'wb').write(make_png(SQW, SQW, bytes(sq)))

print('ok: _cover_235.png (900x383) + _cover_1x1.png (500x500)')
