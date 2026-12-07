"""GAME.DAT の中のファイルを「追記」で差し替える / 元に戻す（LEGO Indiana Jones 用）。

元のデータ部分は 1 バイトも書き換えません。
  インストール: 末尾に [新しいファイルのデータ][復元情報ブロック 256 バイト][新しい目次] を追記し、
                先頭 8 バイト（目次の位置とサイズ）を新しい目次に向ける。
                目次は元の目次の写しで、差し替えるファイルの位置・サイズだけを変える
                （名前ツリーは変えないので、既存ファイルの差し替えのみ対応）。
  アンインストール: 復元情報ブロックから元の先頭 8 バイトと元のファイルサイズを読み、
                    先頭 8 バイトを戻してファイルを元のサイズに切り詰める。
先頭 u32 の形式: 目次位置 = ((~v) << 8) + 0x100（v の最上位ビットが立っている）。
（ゲームフォルダに置いたバラのファイルは読まれないため、この方式を採用）
"""
import os
import struct

import ttdat

BS = chr(92)
MAGIC = b'INDYJPPATCH\x00'
BLOCK = 256


def _decode(v):
    return ((v ^ 0xffffffff) << 8) + 0x100 if v & 0x80000000 else v


def _encode(off):
    assert off % 256 == 0 and off >= 0x100
    return ((off - 0x100) >> 8) ^ 0xffffffff


def find_restore_block(path):
    """インストール済みなら (orig_size, orig_header8) を返す。"""
    with open(path, 'rb') as f:
        v, _ = struct.unpack('<II', f.read(8))
        off = _decode(v)
        if off < BLOCK:
            return None
        f.seek(off - BLOCK)
        blk = f.read(BLOCK)
    if not blk.startswith(MAGIC):
        return None
    orig_size, = struct.unpack_from('<Q', blk, len(MAGIC))
    return orig_size, blk[len(MAGIC) + 8:len(MAGIC) + 16]


def is_installed(gamedir):
    return find_restore_block(os.path.join(gamedir, 'GAME.DAT')) is not None


def uninstall(gamedir):
    path = os.path.join(gamedir, 'GAME.DAT')
    r = find_restore_block(path)
    if r is None:
        return False
    orig_size, hdr = r
    with open(path, 'r+b') as f:
        f.seek(0)
        f.write(hdr)
        f.truncate(orig_size)
    return True


def read_original(gamedir, names):
    """元の（パッチ前の）目次で names のファイルを読む。"""
    path = os.path.join(gamedir, 'GAME.DAT')
    r = find_restore_block(path)
    dat = ttdat.Dat(path, head=r[1] if r else None)
    return {n: dat.read(dat.by_name[n.replace('/', BS).lower()]) for n in names}


def install(gamedir, files):
    """files: {game path: bytes}。既存のファイルのみ差し替え可能。"""
    path = os.path.join(gamedir, 'GAME.DAT')
    uninstall(gamedir)
    dat = ttdat.Dat(path)
    if dat.unmatched or dat.version != -2:
        raise RuntimeError('GAME.DAT の目次を解釈できません')
    with open(path, 'rb') as f:
        orig_hdr = f.read(8)
    orig_size = os.path.getsize(path)
    info = bytearray(dat.info)
    new = {k.replace('/', BS).lower(): v for k, v in files.items()}
    for name in new:
        if name not in dat.by_name:
            raise KeyError(name)
    with open(path, 'r+b') as f:
        f.seek(0, 2)
        f.write(b'\0' * ((-f.tell()) % 256))
        for name, data in sorted(new.items()):
            off = f.tell()
            f.write(data)
            f.write(b'\0' * ((-f.tell()) % 256))
            e = dat.by_name[name]
            struct.pack_into('<IIII', info, e.pos, off >> 8, len(data), len(data), 0)
        blk = MAGIC + struct.pack('<Q', orig_size) + orig_hdr
        f.write(blk + b'\0' * (BLOCK - len(blk)))
        info_off = f.tell()
        f.write(info)
        f.seek(0)
        f.write(struct.pack('<II', _encode(info_off), len(info)))
    chk = ttdat.Dat(path)
    for name, data in new.items():
        e = chk.by_name.get(name)
        if e is None or chk.read(e) != data:
            uninstall(gamedir)
            raise RuntimeError('書き込み後の検証に失敗したため元に戻しました: ' + name)
    return len(new)
