"""LEGOIndy.exe の PC 専用メニュー文字列（英語表 2 つ、各 38 項目）と
  操作設定画面のボタン名（英語表 1 つ、56 項目）を日本語に向け直す。

  末尾の署名（証明書）を外して読み取り専用セクション .jptext を足し、そこに UTF-8 の訳文を書く。
  英語表 {u32 id, u32 文字列 VA} / ボタン名表 {u32 文字列 VA} のポインタだけを書き換える。
  キャラクター名をスタック上の小さな領域（16 バイト）に strcpy する箇所は、日本語名であふれて落ちるので
  .jptext 内の 256 バイトの固定領域に付け替える（NAME_BUF_PATCHES）。
  また、テクスチャ読み込み時に DDS の大きさとして渡される固定値 0x200000（2MB）を 16MB に広げる
  （0x703b3a: mov dword ptr [eax+0x78], 0x200000。2MB を超える .fnt はテクスチャ生成に失敗して落ちる）。
  元の exe は LEGOIndy.exe.jpbak として残し、元に戻す時はそれを書き戻す。
  （exe の文字列は UTF-8。デジタル署名は無効になるが起動には影響しない）
"""
import hashlib
import os
import shutil
import struct

EXE = 'LEGOIndy.exe'
BAK = 'LEGOIndy.exe.jpbak'
ORIG_SHA1 = 'c56c1414e936aca68c91d62b88a8b0a869839483'  # Amazon Games 版（installer/Installer.cs と同じ）
TABLES = (0x521d10, 0x521e48)  # ファイル位置
NSTR = 38
DDS_LIMIT_OFF = 0x303b3a  # ファイル位置
DDS_LIMIT_OLD = bytes.fromhex('c740780000200000')[:7]
DDS_LIMIT_NEW = bytes.fromhex('c7407800000001')  # 0x01000000
IMAGE_BASE = 0x400000
BUTTON_TABLE = 0x51cd70  # 英語のボタン名表（ファイル位置、u32 文字列 VA × 56）
NBTN = 56
NAME_BUF = 256
# キャラクター名を strcpy するスタック上の領域（0x64c は 16 バイトしかなく、UTF-8 の日本語名であふれて
# GS チェック 0xc0000409 で落ちる）を、.jptext の中の固定領域に付け替える。
# (ファイル位置, 元のバイト列, 新しいバイト列を作る関数(領域の VA))
NAME_BUF_PATCHES = [
    # 0x64c6f5: push 0 / lea eax,[esp+0x54] / push eax / push 0  →  push 0 / push buf / push 0
    (0, 0x24c6f5, bytes.fromhex('6a008d442454506a00'), lambda b: b'\x6a\x00\x68' + struct.pack('<I', b) + b'\x6a\x00'),
    # 0x64c742: lea eax,[esp+0x8c]（同じ領域を描画に渡す）  →  mov eax, buf / nop / nop
    (0, 0x24c742, bytes.fromhex('8d84248c000000'), lambda b: b'\xb8' + struct.pack('<I', b) + b'\x90\x90'),
    # 0x49933f: lea eax,[esp+0x98]（HUD の名前、64 バイト）
    (1, 0x09933f, bytes.fromhex('8d842498000000'), lambda b: b'\xb8' + struct.pack('<I', b) + b'\x90\x90'),
    # 0x4dfbc9: lea edx,[esp+0x178]（60 バイト）
    (2, 0x0dfbc9, bytes.fromhex('8d942478010000'), lambda b: b'\xba' + struct.pack('<I', b) + b'\x90\x90'),
]
NNAME_BUF = 3


def _sections(d):
    pe = struct.unpack_from('<I', d, 0x3c)[0]
    n = struct.unpack_from('<H', d, pe + 6)[0]
    so = pe + 24 + struct.unpack_from('<H', d, pe + 20)[0]
    out = []
    for i in range(n):
        name, vs, va, rs, ra = struct.unpack_from('<8sIIII', d, so + 40 * i)
        out.append((name.rstrip(b'\0').decode(), vs, va, rs, ra, so + 40 * i))
    return out


def _f2v(secs, off):
    for _, vs, va, rs, ra, _h in secs:
        if ra <= off < ra + rs:
            return IMAGE_BASE + va + off - ra
    raise ValueError(off)


def _v2f(secs, v):
    v -= IMAGE_BASE
    for _, vs, va, rs, ra, _h in secs:
        if va <= v < va + rs:
            return ra + v - va
    raise ValueError(v)


def read_table(d, secs, t):
    out = []
    for i in range(NSTR):
        sid, p = struct.unpack_from('<II', d, t + 8 * i)
        o = _v2f(secs, p)
        out.append((sid, d[o:d.index(b'\0', o)].decode('utf-8')))
    return out


def check(d):
    secs = _sections(d)
    a, b = (read_table(d, secs, t) for t in TABLES)
    assert sorted(a) == sorted(b) and dict(a)[1] == 'Quit to Windows', '対応していない LEGOIndy.exe です'


def read_buttons(d, secs):
    out = []
    for i in range(NBTN):
        p, = struct.unpack_from('<I', d, BUTTON_TABLE + 4 * i)
        o = _v2f(secs, p)
        out.append(d[o:d.index(b'\0', o)].decode('utf-8'))
    return out


def _add_section(d, data, bss=0):
    """署名（ファイル末尾の証明書）を外し、そこに読み書きできるセクション .jptext を足す。
    data の後ろに bss バイトの 0 の領域を取る。新セクションの VA を返す。"""
    pe = struct.unpack_from('<I', d, 0x3c)[0]
    oh = pe + 24
    ns = struct.unpack_from('<H', d, pe + 6)[0]
    so = oh + struct.unpack_from('<H', d, pe + 20)[0]
    salign, falign = struct.unpack_from('<II', d, oh + 32)
    if any(d[so + 40 * ns:so + 40 * (ns + 1)]) or so + 40 * (ns + 1) > 0x1000:
        raise RuntimeError('セクション表に空きがありません')
    cert_off, cert_size = struct.unpack_from('<II', d, oh + 96 + 8 * 4)
    if cert_off and cert_off + cert_size == len(d):
        del d[cert_off:]
        struct.pack_into('<II', d, oh + 96 + 8 * 4, 0, 0)
    raw = (len(d) + falign - 1) & ~(falign - 1)
    d.extend(b'\0' * (raw - len(d)))
    data = data + b'\0' * bss
    size = (len(data) + falign - 1) & ~(falign - 1)
    d.extend(data + b'\0' * (size - len(data)))
    image = struct.unpack_from('<I', d, oh + 56)[0]
    va = image
    struct.pack_into('<8sIIIIIIHHI', d, so + 40 * ns, b'.jptext', len(data), va, size, raw,
                     0, 0, 0, 0, 0xC0000040)  # 初期化済みデータ・読み書き可
    struct.pack_into('<H', d, pe + 6, ns + 1)
    struct.pack_into('<I', d, oh + 56, (va + size + salign - 1) & ~(salign - 1))
    struct.pack_into('<I', d, oh + 64, 0)  # CheckSum
    return IMAGE_BASE + va


def patch_bytes(d, tr, buttons=None):
    """d: 元の exe, tr: {id: 訳文}, buttons: {ボタン名表の番号: 訳}。新しい exe の bytes を返す。"""
    d = bytearray(d)
    check(d)
    buttons = buttons or {}
    secs = _sections(d)
    btn_en = read_buttons(d, secs)
    if btn_en[14] != 'Left Stick Left':
        raise RuntimeError('ボタン名の表が想定と違います')
    buttons = {btn_en[i]: v for i, v in buttons.items()}  # 訳文は英語名ごとに 1 つ置く（並びは英語名順）
    # 訳文を 1 つの塊にまとめ、新セクションに置く
    blob = bytearray()
    offs = {}
    for key, s in [(('id', k), tr[k]) for k in sorted(tr)] + [(('btn', k), v) for k, v in sorted(buttons.items())]:
        offs[key] = len(blob)
        blob += s.encode('utf-8') + b'\0'
        blob += b'\0' * (-len(blob) % 4)
    if d[DDS_LIMIT_OFF:DDS_LIMIT_OFF + 7] != DDS_LIMIT_OLD:
        raise RuntimeError('DDS サイズ上限の箇所が想定と違います')
    d[DDS_LIMIT_OFF:DDS_LIMIT_OFF + 7] = DDS_LIMIT_NEW
    for _, off, old, _f in NAME_BUF_PATCHES:
        if d[off:off + len(old)] != old:
            raise RuntimeError(f'名前のコピー先の箇所（{off:#x}）が想定と違います')
    bufs_at = len(blob)
    base = _add_section(d, bytes(blob), NAME_BUF * NNAME_BUF)
    for idx, off, old, make in NAME_BUF_PATCHES:
        new = make(base + bufs_at + NAME_BUF * idx)
        assert len(new) == len(old)
        d[off:off + len(new)] = new
    for t in TABLES:
        for i in range(NSTR):
            sid, = struct.unpack_from('<I', d, t + 8 * i)
            if ('id', sid) in offs:
                struct.pack_into('<I', d, t + 8 * i + 4, base + offs[('id', sid)])
    for i, en in enumerate(btn_en):
        if ('btn', en) in offs:
            struct.pack_into('<I', d, BUTTON_TABLE + 4 * i, base + offs[('btn', en)])
    return bytes(d)


def install(gamedir, tr, buttons=None):
    exe, bak = os.path.join(gamedir, EXE), os.path.join(gamedir, BAK)
    if not os.path.exists(bak):
        with open(exe, 'rb') as f:
            check(f.read())
        shutil.copy2(exe, bak)
    with open(bak, 'rb') as f:
        new = patch_bytes(f.read(), tr, buttons)
    with open(exe, 'wb') as f:
        f.write(new)


def uninstall(gamedir):
    exe, bak = os.path.join(gamedir, EXE), os.path.join(gamedir, BAK)
    if not os.path.exists(bak):
        return False
    shutil.copy2(bak, exe)
    os.remove(bak)
    return True


def load_tsv(path):
    tr = {}
    with open(path, encoding='utf-8') as f:
        for line in f:
            line = line.rstrip('\n')
            if line:
                k, v = line.split('\t', 1)
                tr[int(k)] = v
    return tr
