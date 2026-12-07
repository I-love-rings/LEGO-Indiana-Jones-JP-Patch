"""LEGO Indiana Jones (2008) の .fnt フォント (stuff\\text\\font_pc.fnt など) の読み書き。

すべてリトルエンディアン。ポインタは「そのフィールド自身の位置からの相対値」。
  0x00 u32 -> 末尾の再配置表 (rel)
  0x04 u32 -> 0x10 (rel)
  0x08 u32 -> DDS (rel)
  0x10..  : 0x14=1, 0x18 = map_end - 8, 0x1c = 字形数, 0x20 = 対応表の項目数(終端込み),
            0x24 f32 高さ, 0x28 f32 ベースライン, 0x2c f32 (12.0)
  0x44 u32 -> 字形表 (rel)  ... 字形数 * {f32 x, f32 y, f32 w}（テクスチャ上のピクセル）
  0x48 u32 -> 対応表 (rel)  ... {u16 code, u16 glyph} を code 昇順、{0xffff,0xffff} で終端
  0x80 境界: テクスチャ記述 0x80 バイト（+0 w, +4 h, +0x40 mip 数, +0x44 DDS サイズ）
  DDS（DXT5, ミップマップ付き）
  再配置表: u32 n, n * i32（自身の位置からの相対で、ポインタ欄の位置を指す）
"""
import struct


def _rel(b, pos):
    v, = struct.unpack_from('<i', b, pos)
    return pos + v if v else 0


class Font:
    @classmethod
    def parse(cls, b):
        f = cls()
        f.raw = b
        f.head = bytearray(b[:0x60])
        ng, nm = struct.unpack_from('<II', b, 0x1c)
        gt, mt = _rel(b, 0x44), _rel(b, 0x48)
        assert gt == 0x60, hex(gt)
        f.glyphs = [list(struct.unpack_from('<3f', b, gt + 12 * i)) for i in range(ng)]
        f.map = []  # (code, glyph)。原本には同じ文字の重複があるので一覧で持つ
        p = mt
        for _ in range(nm):
            c, g = struct.unpack_from('<HH', b, p)
            p += 4
            if c == 0xffff:
                break
            f.map.append((c, g))
        f.cmap = {c: g for c, g in f.map}
        dds = _rel(b, 0x08)
        f.desc = bytearray(b[dds - 0x80:dds])
        reloc = _rel(b, 0x00)
        dsize, = struct.unpack_from('<I', f.desc, 0x44)
        assert dds + dsize == reloc, (dds, dsize, reloc)
        f.dds = b[dds:reloc]
        n, = struct.unpack_from('<I', b, reloc)
        f.reloc_targets = [reloc + 4 + 4 * i + struct.unpack_from('<i', b, reloc + 4 + 4 * i)[0] for i in range(n)]
        f.desc_off = dds - 0x80
        f.height, f.base = struct.unpack_from('<ff', b, 0x24)
        return f

    def add_glyph(self, code, x, y, w):
        if code in self.cmap:
            return
        self.cmap[code] = len(self.glyphs)
        self.map.append((code, len(self.glyphs)))
        self.glyphs.append([float(x), float(y), float(w)])

    def build(self):
        out = bytearray(self.head)
        out += b''.join(struct.pack('<3f', *g) for g in self.glyphs)
        map_off = len(out)
        for c, g in sorted(self.map, key=lambda cg: cg[0]):
            out += struct.pack('<HH', c, g)
        out += b'\xff\xff\xff\xff'
        map_end = len(out)
        nm = (map_end - map_off) // 4
        out += b'\0' * 8
        out += b'\0' * ((-len(out)) % 0x80)
        desc_off = len(out)
        desc = bytearray(self.desc)
        h, w = struct.unpack_from('<II', self.dds, 12)
        mips = max(1, struct.unpack_from('<I', self.dds, 28)[0])
        struct.pack_into('<II', desc, 0, w, h)
        struct.pack_into('<I', desc, 0x40, mips)
        struct.pack_into('<I', desc, 0x44, len(self.dds))
        out += desc
        dds_off = len(out)
        out += self.dds
        reloc = len(out)
        # 再配置表: テクスチャ記述内の項目は位置をずらす
        shift = desc_off - self.desc_off
        targets = [t + shift if t >= self.desc_off else t for t in self.reloc_targets]
        out += struct.pack('<I', len(targets))
        for i, t in enumerate(targets):
            out += struct.pack('<i', t - (reloc + 4 + 4 * i))
        struct.pack_into('<i', out, 0x00, reloc)
        struct.pack_into('<i', out, 0x08, dds_off - 0x08)
        struct.pack_into('<I', out, 0x18, map_end - 8)
        struct.pack_into('<II', out, 0x1c, len(self.glyphs), nm)
        struct.pack_into('<i', out, 0x44, 0x60 - 0x44)
        struct.pack_into('<i', out, 0x48, map_off - 0x48)
        return bytes(out)


if __name__ == '__main__':
    import sys
    for fn in sys.argv[1:]:
        b = open(fn, 'rb').read()
        f = Font.parse(b)
        rb = f.build()
        print(fn, len(f.glyphs), len(f.cmap), 'roundtrip', rb == b, len(rb), len(b))
