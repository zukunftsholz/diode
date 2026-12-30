#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Verify diode binary, PE sections, embedded manifest/PNG, ICO structure, logo.png, and build.bat."""
import os
import struct
import sys
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICO_PATH = os.path.join(ROOT, "assets", "diode.ico")
DUP_ICO_PATH = os.path.join(ROOT, "build48", "diode.ico")
LOGO_PATH = os.path.join(ROOT, "assets", "logo.png")
EXE_PATH = os.path.join(ROOT, "build48", "bin", "Release", "diode.exe")
BAT_PATH = os.path.join(ROOT, "build.bat")


def verify_png_bytes(data, expected_w, expected_h, label, expected_color_type=None):
    assert data[:8] == b"\x89PNG\r\n\x1a\n", f"{label}: invalid PNG signature"
    pos = 8
    idat = bytearray()
    ihdr = None
    plte = None
    trns = b""
    saw_iend = False
    while pos < len(data):
        length = struct.unpack_from(">I", data, pos)[0]
        ctype = data[pos + 4 : pos + 8]
        payload = data[pos + 8 : pos + 8 + length]
        expected_crc = struct.unpack_from(">I", data, pos + 8 + length)[0]
        actual_crc = zlib.crc32(ctype + payload) & 0xFFFFFFFF
        assert actual_crc == expected_crc, f"{label}: CRC mismatch in chunk {ctype!r}"
        if ctype == b"IHDR":
            ihdr = struct.unpack(">IIBBBBB", payload)
        elif ctype == b"PLTE":
            plte = payload
        elif ctype == b"tRNS":
            trns = payload
        elif ctype == b"IDAT":
            idat.extend(payload)
        elif ctype == b"IEND":
            saw_iend = True
        pos += 12 + length
    assert saw_iend, f"{label}: missing IEND chunk"
    assert ihdr is not None, f"{label}: missing IHDR chunk"
    w, h, bit_depth, color_type, comp, filt, interlace = ihdr
    assert (w, h) == (expected_w, expected_h), f"{label}: expected {expected_w}x{expected_h}, got {w}x{h}"
    assert bit_depth == 8 and color_type in (3, 6), f"{label}: unsupported bit_depth/color_type {bit_depth}/{color_type}"
    if expected_color_type is not None:
        assert color_type == expected_color_type, f"{label}: expected color_type {expected_color_type}, got {color_type}"
    assert comp == 0 and filt == 0 and interlace == 0, f"{label}: unexpected PNG flags"

    bpp = 4 if color_type == 6 else 1
    raw = zlib.decompress(bytes(idat))
    stride = w * bpp
    expected_len = h * (1 + stride)
    assert len(raw) == expected_len, f"{label}: decompressed size {len(raw)} != {expected_len}"

    def paeth(a, b, c):
        p = a + b - c
        pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
        if pa <= pb and pa <= pc:
            return a
        return b if pb <= pc else c

    prev = bytes(stride)
    rows = []
    idx = 0
    for _y in range(h):
        ft = raw[idx]
        idx += 1
        src = raw[idx : idx + stride]
        idx += stride
        out = bytearray(stride)
        for x in range(stride):
            a = out[x - bpp] if x >= bpp else 0
            b = prev[x]
            c = prev[x - bpp] if x >= bpp else 0
            if ft == 0:
                out[x] = src[x]
            elif ft == 1:
                out[x] = (src[x] + a) & 0xFF
            elif ft == 2:
                out[x] = (src[x] + b) & 0xFF
            elif ft == 3:
                out[x] = (src[x] + ((a + b) >> 1)) & 0xFF
            elif ft == 4:
                out[x] = (src[x] + paeth(a, b, c)) & 0xFF
            else:
                raise AssertionError(f"{label}: invalid PNG filter {ft}")
        rows.append(out)
        prev = out

    palette = None
    if color_type == 3:
        assert plte is not None and len(plte) % 3 == 0 and len(plte) > 0, f"{label}: invalid PLTE"
        palette = []
        n_colors = len(plte) // 3
        for pi in range(n_colors):
            r, g, b = plte[pi * 3], plte[pi * 3 + 1], plte[pi * 3 + 2]
            a = trns[pi] if pi < len(trns) else 255
            palette.append((r, g, b, a))

    def get_rgba(px, py):
        if color_type == 6:
            return tuple(rows[py][px * 4 : px * 4 + 4])
        return palette[rows[py][px]]

    for name, (cx, cy) in [
        ("top-left", (0, 0)),
        ("top-right", (w - 1, 0)),
        ("bottom-left", (0, h - 1)),
        ("bottom-right", (w - 1, h - 1)),
    ]:
        px = get_rgba(cx, cy)
        assert px == (0, 0, 0, 0), f"{label}: {name} corner not transparent: {px}"
    center = get_rgba(w // 2, h // 2)
    assert center[3] == 255 and center[0] > 180, f"{label}: center pixel unexpected: {center}"


def verify_ico():
    assert not os.path.exists(DUP_ICO_PATH), f"Duplicate ICO should not exist: {DUP_ICO_PATH}"
    data = open(ICO_PATH, "rb").read()
    assert len(data) < 18 * 1024, f"assets/diode.ico too large: {len(data)} bytes"
    reserved, itype, count = struct.unpack_from("<HHH", data, 0)
    assert reserved == 0 and itype == 1, "Invalid ICO header"
    assert count == 5, f"Expected 5 icon entries, got {count}"

    expected_sizes = [16, 24, 32, 48, 256]
    actual_sizes = []
    print(f"[ICO] {ICO_PATH}: {len(data)} bytes ({len(data)/1024:.2f} KiB), {count} entries")
    for i in range(count):
        w, h, _cols, _rsv, planes, bpp, sz, off = struct.unpack_from("<BBBBHHII", data, 6 + i * 16)
        w = w or 256
        h = h or 256
        assert w == h, f"Non-square icon entry: {w}x{h}"
        assert planes == 1 and bpp == 32, f"Unexpected planes/bpp for {w}: {planes}/{bpp}"
        actual_sizes.append(w)
        entry = data[off : off + sz]
        assert len(entry) == sz, f"Truncated icon entry for {w}x{h}"
        if w in (48, 256):
            verify_png_bytes(entry, w, h, f"ICO {w}x{h} PNG(IDX)", expected_color_type=3)
            print(f"  - {w:3d}x{h:<3d} PNG(IDX)  {sz:6d} B (CRCs, PLTE+tRNS & transparent corners OK)")
        elif w == 32:
            verify_png_bytes(entry, w, h, f"ICO {w}x{h} PNG(RGBA)", expected_color_type=6)
            print(f"  - {w:3d}x{h:<3d} PNG(RGBA) {sz:6d} B (CRCs & transparent corners OK)")
        else:
            hdr_sz, dw, dh, dplanes, dbpp = struct.unpack_from("<IiiHH", entry, 0)
            assert hdr_sz == 40 and dw == w and dh == h * 2 and dplanes == 1 and dbpp == 32
            xor_size = w * h * 4
            mask_stride = ((w + 31) // 32) * 4
            assert sz == 40 + xor_size + mask_stride * h, f"Unexpected DIB size for {w}x{h}"
            tl_off = 40 + (h - 1) * w * 4
            tl_bgra = tuple(entry[tl_off : tl_off + 4])
            assert tl_bgra[3] == 0, f"DIB {w}x{h} (0,0) pixel alpha expected 0, got {tl_bgra}"
            and_off = 40 + xor_size + (h - 1) * mask_stride
            and_bit = (entry[and_off] >> 7) & 1
            assert and_bit == 1, f"DIB {w}x{h} AND mask bit at (0,0) expected 1, got {and_bit}"
            print(f"  - {w:3d}x{h:<3d} DIB       {sz:6d} B (transparent corner & AND mask OK)")
    assert actual_sizes == expected_sizes, f"Expected sizes {expected_sizes}, got {actual_sizes}"


def verify_logo():
    data = open(LOGO_PATH, "rb").read()
    verify_png_bytes(data, 256, 256, "assets/logo.png")
    print(f"[LOGO] {LOGO_PATH}: {len(data)} bytes ({len(data)/1024:.2f} KiB) OK")


def verify_exe():
    data = open(EXE_PATH, "rb").read()
    total = len(data)
    pe_off = struct.unpack_from("<I", data, 0x3C)[0]
    assert data[pe_off : pe_off + 4] == b"PE\x00\x00", "Invalid PE signature"
    num_sec = struct.unpack_from("<H", data, pe_off + 6)[0]
    opt_sz = struct.unpack_from("<H", data, pe_off + 20)[0]
    sec_off = pe_off + 24 + opt_sz
    rsrc_blob = b""
    print(f"[EXE] {EXE_PATH}: {total} bytes ({total/1024:.2f} KiB)")
    for i in range(num_sec):
        off = sec_off + i * 40
        name = data[off : off + 8].rstrip(b"\x00").decode("ascii", "replace")
        vsz, _vaddr, rsz, rptr = struct.unpack_from("<IIII", data, off + 8)
        print(f"  - {name:8s}: VirtSize={vsz:6d} B  RawSize={rsz:6d} B")
        if name == ".rsrc":
            rsrc_blob = data[rptr : rptr + rsz]

    assert total < 88 * 1024, f"diode.exe exceeds 88 KiB budget: {total} bytes"
    assert b"PerMonitorV2" in rsrc_blob, "PerMonitorV2 manifest missing from .rsrc"
    assert b"\x89PNG\r\n\x1a\n" in rsrc_blob, "PNG-in-ICO data missing from .rsrc"
    print("  - .rsrc checks: PerMonitorV2 manifest present, PNG-in-ICO present")


def verify_bat_crlf():
    data = open(BAT_PATH, "rb").read()
    assert b"\n" in data, "build.bat appears empty"
    lf_count = data.count(b"\n")
    crlf_count = data.count(b"\r\n")
    assert lf_count == crlf_count, f"build.bat has mixed line endings: LF={lf_count}, CRLF={crlf_count}"
    print(f"[BAT] {BAT_PATH}: {crlf_count} CRLF lines OK")


def main():
    verify_ico()
    verify_logo()
    verify_exe()
    verify_bat_crlf()
    print("ALL BINARY CHECKS PASSED")


if __name__ == "__main__":
    main()
