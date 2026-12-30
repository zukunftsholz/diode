# -*- coding: utf-8 -*-
# diode.ico / logo.png 生成器：纯 Python 标准库（无第三方依赖）
# 4x4 超采样 SDF + 预乘 Alpha 合成 + 32bpp DIB（16/24px）+ 排序调色板/最优滤波 PNG-in-ICO（32/48/256px）
import math
import os
import struct
import zlib

SIG = 0.075
SAMPLES = 4


# ---------- 几何 SDF（0..1 空间，y 向下） ----------
def sd_round_rect(px, py, cx, cy, hx, hy, r):
    qx = abs(px - cx) - (hx - r)
    qy = abs(py - cy) - (hy - r)
    ox = max(qx, 0.0)
    oy = max(qy, 0.0)
    return math.hypot(ox, oy) + min(max(qx, qy), 0.0) - r


def sd_box(px, py, x0, y0, x1, y1):
    cx = (x0 + x1) * 0.5
    cy = (y0 + y1) * 0.5
    hx = (x1 - x0) * 0.5
    hy = (y1 - y0) * 0.5
    qx = abs(px - cx) - hx
    qy = abs(py - cy) - hy
    ox = max(qx, 0.0)
    oy = max(qy, 0.0)
    return math.hypot(ox, oy) + min(max(qx, qy), 0.0)


def sd_triangle(px, py):
    # 凸多边形：三条边的有向距离取 max（外侧为正）
    pts = ((0.28, 0.30), (0.28, 0.70), (0.58, 0.50))
    inside = (0.30, 0.50)
    d = -1e9
    for i in range(3):
        v0 = pts[i]
        v1 = pts[(i + 1) % 3]
        ex = v1[0] - v0[0]
        ey = v1[1] - v0[1]
        ln = math.hypot(ex, ey)
        nx = ey / ln
        ny = -ex / ln
        if (inside[0] - v0[0]) * nx + (inside[1] - v0[1]) * ny > 0:
            nx = -nx
            ny = -ny
        val = (px - v0[0]) * nx + (py - v0[1]) * ny
        if val > d:
            d = val
    return d


def sd_sym(px, py):
    return min(
        sd_triangle(px, py),
        sd_box(px, py, 0.615, 0.295, 0.685, 0.705),  # 竖条
        sd_box(px, py, 0.135, 0.482, 0.280, 0.518),  # 左引线
        sd_box(px, py, 0.685, 0.482, 0.855, 0.518),  # 右引线
    )


def clamp255(v):
    if v <= 0.0:
        return 0
    if v >= 255.0:
        return 255
    return int(round(v))


def render(size):
    # 4x4 超采样并按预乘 Alpha 合成，彻底消除圆角外的黑边/不透明四角
    aa = 0.5 / size
    inv_2aa = 1.0 / (2.0 * aa)
    n_sub = SAMPLES * SAMPLES
    offsets = [(k + 0.5) / SAMPLES for k in range(SAMPLES)]
    pix = [(0, 0, 0, 0)] * (size * size)
    for j in range(size):
        row = j * size
        for i in range(size):
            ra = ga = ba = alpha_sum = 0.0
            for sj in offsets:
                py = (j + sj) / size
                br0 = 36.0 + (22.0 - 36.0) * py
                bg0 = 41.0 + (26.0 - 41.0) * py
                bb0 = 52.0 + (33.0 - 52.0) * py
                for si in offsets:
                    px = (i + si) / size
                    d_bg = sd_round_rect(px, py, 0.5, 0.5, 0.478, 0.478, 0.20)
                    bg_cov = (aa - d_bg) * inv_2aa
                    if bg_cov <= 0.0:
                        continue
                    if bg_cov > 1.0:
                        bg_cov = 1.0

                    d_sym = sd_sym(px, py)
                    r = br0
                    g = bg0
                    b = bb0
                    edge = 0.012 - d_bg
                    if edge > 0.0:
                        k = edge / 0.012
                        if k > 1.0:
                            k = 1.0
                        r += 14.0 * k
                        g += 16.0 * k
                        b += 22.0 * k
                    gl = math.exp(-(d_sym * d_sym) / (SIG * SIG)) if d_sym > 0.0 else 1.0
                    r += 255.0 * gl * 0.42
                    g += 165.0 * gl * 0.42
                    b += 30.0 * gl * 0.42
                    if d_sym < aa:
                        cov = (aa - d_sym) * inv_2aa
                        if cov < 0.0:
                            cov = 0.0
                        elif cov > 1.0:
                            cov = 1.0
                        r = r * (1.0 - cov) + 255.0 * cov
                        g = g * (1.0 - cov) + 182.0 * cov
                        b = b * (1.0 - cov) + 46.0 * cov
                    if r > 255.0:
                        r = 255.0
                    elif r < 0.0:
                        r = 0.0
                    if g > 255.0:
                        g = 255.0
                    elif g < 0.0:
                        g = 0.0
                    if b > 255.0:
                        b = 255.0
                    elif b < 0.0:
                        b = 0.0

                    ra += r * bg_cov
                    ga += g * bg_cov
                    ba += b * bg_cov
                    alpha_sum += bg_cov

            if alpha_sum > 0.0:
                a = clamp255(alpha_sum / n_sub * 255.0)
                if a == 0:
                    pix[row + i] = (0, 0, 0, 0)
                else:
                    pix[row + i] = (
                        clamp255(ra / alpha_sum),
                        clamp255(ga / alpha_sum),
                        clamp255(ba / alpha_sum),
                        a,
                    )
    return pix


# ---------- 自适应滤波 PNG 编码（0=None, 1=Sub, 2=Up, 3=Average, 4=Paeth） ----------
def _paeth(a, b, c):
    p = a + b - c
    pa = abs(p - a)
    pb = abs(p - b)
    pc = abs(p - c)
    if pa <= pb and pa <= pc:
        return a
    if pb <= pc:
        return b
    return c


def _filter_score(buf):
    return sum(v if v < 128 else 256 - v for v in buf)


def _adaptive_filter_rows(row_bytes_list, bpp):
    row_len = len(row_bytes_list[0])
    raw = bytearray()
    prev = bytes(row_len)
    for row_b in row_bytes_list:
        best_f = 0
        best_b = row_b
        best_s = _filter_score(row_b)

        # Sub (1)
        f1 = bytes((row_b[k] - (row_b[k - bpp] if k >= bpp else 0)) & 0xFF for k in range(row_len))
        s1 = _filter_score(f1)
        if s1 < best_s:
            best_f, best_b, best_s = 1, f1, s1

        # Up (2)
        f2 = bytes((row_b[k] - prev[k]) & 0xFF for k in range(row_len))
        s2 = _filter_score(f2)
        if s2 < best_s:
            best_f, best_b, best_s = 2, f2, s2

        # Average (3)
        f3 = bytes(
            (row_b[k] - (((row_b[k - bpp] if k >= bpp else 0) + prev[k]) >> 1)) & 0xFF
            for k in range(row_len)
        )
        s3 = _filter_score(f3)
        if s3 < best_s:
            best_f, best_b, best_s = 3, f3, s3

        # Paeth (4)
        f4 = bytes(
            (
                row_b[k]
                - _paeth(
                    row_b[k - bpp] if k >= bpp else 0,
                    prev[k],
                    prev[k - bpp] if k >= bpp else 0,
                )
            )
            & 0xFF
            for k in range(row_len)
        )
        s4 = _filter_score(f4)
        if s4 < best_s:
            best_f, best_b, best_s = 4, f4, s4

        raw.append(best_f)
        raw.extend(best_b)
        prev = row_b
    return bytes(raw)


def _png_chunk(tag, data):
    c = struct.pack('>I', len(data)) + tag + data
    return c + struct.pack('>I', zlib.crc32(tag + data) & 0xFFFFFFFF)


def encode_png(pix, w, h):
    row_bytes_list = []
    for j in range(h):
        row = bytearray(w * 4)
        base = j * w
        for i in range(w):
            r, g, b, a = pix[base + i]
            off = i * 4
            row[off] = r
            row[off + 1] = g
            row[off + 2] = b
            row[off + 3] = a
        row_bytes_list.append(bytes(row))
    raw = _adaptive_filter_rows(row_bytes_list, 4)
    png = b'\x89PNG\r\n\x1a\n'
    png += _png_chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0))
    png += _png_chunk(b'IDAT', zlib.compress(raw, 9))
    png += _png_chunk(b'IEND', b'')
    return png


def _median_cut_palette(pix, max_opaque=255):
    opaque = [p for p in pix if p[3] > 0]
    buckets = [opaque] if opaque else []
    while len(buckets) < max_opaque:
        best_i = -1
        best_score = -1
        best_ch = 0
        for idx, b in enumerate(buckets):
            if len(b) < 2:
                continue
            for ch in range(4):
                vals = [p[ch] for p in b]
                score = (max(vals) - min(vals)) * len(b)
                if score > best_score:
                    best_i = idx
                    best_score = score
                    best_ch = ch
        if best_i < 0 or best_score == 0:
            break
        b = buckets.pop(best_i)
        b.sort(key=lambda p: p[best_ch])
        mid = len(b) // 2
        buckets.append(b[:mid])
        buckets.append(b[mid:])

    pal = [(0, 0, 0, 0)]
    for b in buckets:
        n = len(b)
        pal.append((
            sum(p[0] for p in b) // n,
            sum(p[1] for p in b) // n,
            sum(p[2] for p in b) // n,
            sum(p[3] for p in b) // n,
        ))
    return pal


def encode_indexed_png(pix, w, h, max_opaque=255):
    # 8-bit 索引 PNG（color type 3）：索引 0 固定全透明 (0,0,0,0)，按 (alpha, 亮度) 排序以提升压缩率
    pal = _median_cut_palette(pix, max_opaque)
    pal = [pal[0]] + sorted(pal[1:], key=lambda c: (c[3], c[0] * 299 + c[1] * 587 + c[2] * 114))
    cache = {(0, 0, 0, 0): 0}
    idxs = bytearray(len(pix))
    for k, p in enumerate(pix):
        if p[3] == 0:
            idxs[k] = 0
            continue
        found = cache.get(p)
        if found is None:
            r, g, b, a = p
            best_j = 1
            best_d = 10 ** 9
            for j in range(1, len(pal)):
                pr, pg, pb, pa = pal[j]
                dr = r - pr
                dg = g - pg
                db = b - pb
                da = a - pa
                d = dr * dr + dg * dg + db * db + 4 * da * da
                if d < best_d:
                    best_d = d
                    best_j = j
            cache[p] = best_j
            found = best_j
        idxs[k] = found

    row_bytes_list = [bytes(idxs[j * w : (j + 1) * w]) for j in range(h)]
    raw_none = b''.join(b'\x00' + r for r in row_bytes_list)
    raw_adap = _adaptive_filter_rows(row_bytes_list, 1)
    best_idat = min(zlib.compress(raw_none, 9), zlib.compress(raw_adap, 9), key=len)
    plte = b''.join(bytes((r, g, b)) for r, g, b, _a in pal)
    trns = bytes(a for _r, _g, _b, a in pal).rstrip(b'\xff')

    png = b'\x89PNG\r\n\x1a\n'
    png += _png_chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 3, 0, 0, 0))
    png += _png_chunk(b'PLTE', plte)
    if trns:
        png += _png_chunk(b'tRNS', trns)
    png += _png_chunk(b'IDAT', best_idat)
    png += _png_chunk(b'IEND', b'')
    return png


def to_dib(pix, w, h):
    # BITMAPINFOHEADER + 自底向上 32bpp BGRA + 正确 1-bit AND 掩码（alpha==0 置 1）
    mask_stride = ((w + 31) // 32) * 4
    img_size = w * h * 4 + mask_stride * h
    header = struct.pack('<IiiHHIIiiII', 40, w, h * 2, 1, 32, 0, img_size, 0, 0, 0, 0)
    xor_body = bytearray()
    and_body = bytearray()
    for j in range(h - 1, -1, -1):
        base = j * w
        mask_row = bytearray(mask_stride)
        for i in range(w):
            r, g, b, a = pix[base + i]
            if a == 0:
                xor_body.extend((0, 0, 0, 0))
                mask_row[i >> 3] |= 0x80 >> (i & 7)
            else:
                xor_body.extend((b, g, r, a))
        and_body.extend(mask_row)
    return header + bytes(xor_body) + bytes(and_body)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    assets_dir = os.path.normpath(os.path.join(here, '..', 'assets'))
    os.makedirs(assets_dir, exist_ok=True)

    # 微软推荐 5 档尺寸（Vista+ 原生支持 PNG-in-ICO）：
    #   16/24 使用 32bpp DIB 保全旧工具兼容
    #   32 使用无损 RGBA PNG-in-ICO
    #   48 使用 256 色排序调色板索引 PNG；256 使用 128 色排序调色板索引 PNG（assets/logo.png 保持真彩 RGBA）
    sizes = [16, 24, 32, 48, 256]
    entries = []
    logo_png = None
    for s in sizes:
        pix = render(s)
        if s == 256:
            logo_png = encode_png(pix, s, s)
            entries.append((s, encode_indexed_png(pix, s, s, 127), 'PNG(IDX)'))
        elif s == 48:
            entries.append((s, encode_indexed_png(pix, s, s, 255), 'PNG(IDX)'))
        elif s == 32:
            entries.append((s, encode_png(pix, s, s), 'PNG(RGBA)'))
        else:
            entries.append((s, to_dib(pix, s, s), 'DIB'))

    ico_path = os.path.join(assets_dir, 'diode.ico')
    logo_path = os.path.join(assets_dir, 'logo.png')

    header = struct.pack('<HHH', 0, 1, len(entries))
    off = 6 + 16 * len(entries)
    blob = bytearray(header)
    datas = []
    for s, data, _kind in entries:
        dim = s if s < 256 else 0
        blob += struct.pack('<BBBBHHII', dim, dim, 0, 0, 1, 32, len(data), off)
        off += len(data)
        datas.append(data)
    for d in datas:
        blob += d

    with open(ico_path, 'wb') as f:
        f.write(bytes(blob))
    with open(logo_path, 'wb') as f:
        f.write(logo_png)

    for s, data, kind in entries:
        print('  %3dx%-3d %-9s %6d bytes' % (s, s, kind, len(data)))
    print('ico:', ico_path, os.path.getsize(ico_path), 'bytes,', len(entries), 'sizes')
    print('logo:', logo_path, os.path.getsize(logo_path), 'bytes')


if __name__ == '__main__':
    main()
