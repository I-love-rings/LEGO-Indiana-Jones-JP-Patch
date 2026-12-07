"""開発用: 自分の GAME.DAT と LEGOIndy.exe に日本語化を適用する / --uninstall で元に戻す。

  python make_patch.py [--game DIR] [--test]   適用（--test は数項目だけの表示テスト）
  python make_patch.py --uninstall
"""
import argparse
import csv
import json
import os
import re

import build_font
import exe_patch
import gamedat_patch

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
DEFAULT_GAME = r'D:\Amazon Games\Library\LEGO Indiana Jones - The Original'
TEXTS = [r'stuff\text\english.txt', r'stuff\text\american.txt']
FONT = r'stuff\text\font_pc.fnt'
TRC = r'stuff\text\trc.csv'
LINE = re.compile(r'^(\d+)(\s+(?:pc\s+)?)"([^"]*)"(.*)$')  # 「1270 pc "..."」の行もある


def apply_text(src, tr):
    """english.txt / american.txt（UTF-8 BOM, CRLF）の訳文を置き換える。書式（タブ・行末コメント）は保つ。"""
    text = src.decode('utf-8-sig')
    out = []
    for line in text.split('\r\n'):
        m = LINE.match(line)
        if m and m.group(1) in tr:
            line = f'{m.group(1)}{m.group(2)}"{tr[m.group(1)]}"{m.group(4)}'
        out.append(line)
    return b'\xef\xbb\xbf' + '\r\n'.join(out).encode('utf-8')


def apply_trc(src, tr):
    """trc.csv（UTF-16 LE BOM, CRLF。値は "" で囲み、空欄は囲まない）の ENGLISH / AMERICAN 列を置き換える。"""
    text = src.decode('utf-16')
    out = []
    for line in text.split('\r\n'):
        if line.startswith('"'):
            r = next(csv.reader([line]))
            if r[0] in tr:
                r[1] = r[6] = tr[r[0]]
                line = ','.join('"' + f + '"' if f else '' for f in r)
        out.append(line)
    return b'\xff\xfe' + '\r\n'.join(out).encode('utf-16-le')


def load_tsv(name, with_src=False):
    """「キー<TAB>訳」または「キー<TAB>原文ハッシュ<TAB>訳」の TSV。# の行は注釈。"""
    tr = {}
    with open(os.path.join(ROOT, 'translation', name), encoding='utf-8') as f:
        for line in f:
            line = line.rstrip('\n')
            if line and not line.startswith('#'):
                p = line.split('\t')
                tr[p[0]] = (p[1], p[-1]) if with_src else p[-1]
    return tr


def load_translation(test):
    if test:
        return {'701': 'ニューゲーム', '702': 'ロード', '712': 'オプション', '662': 'エクストラ',
                '716': '終了', '57': 'ストーリーを続ける', '59': 'キャラクター'}
    with open(os.path.join(ROOT, 'translation', 'ja.json'), encoding='utf-8') as f:
        return {k: v['ja'] for k, v in json.load(f).items() if v.get('ja')}


def build_files(game, tr, trc, extra_chars=''):
    orig = gamedat_patch.read_original(game, TEXTS + [FONT, TRC])
    files = {n: apply_text(orig[n], tr) for n in TEXTS}
    files[TRC] = apply_trc(orig[TRC], trc)
    chars = set(''.join(tr.values()) + ''.join(trc.values()) + extra_chars)
    jp, img, is_ofl = build_font.render_jpfont(chars)
    files[FONT] = build_font.compose(orig[FONT], jp)
    return files, img


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--game', default=DEFAULT_GAME)
    ap.add_argument('--test', action='store_true')
    ap.add_argument('--uninstall', action='store_true')
    a = ap.parse_args()
    if a.uninstall:
        r1 = gamedat_patch.uninstall(a.game)
        r2 = exe_patch.uninstall(a.game)
        print('元に戻しました' if (r1 or r2) else '適用されていません')
        return
    tr = load_translation(a.test)
    trc = {} if a.test else load_tsv('trc_ja.tsv')
    exe_tr = {} if a.test else exe_patch.load_tsv(os.path.join(ROOT, 'translation', 'exe_ja.tsv'))
    buttons = {} if a.test else {int(k): v for k, v in load_tsv('buttons_ja.tsv').items()}
    files, img = build_files(a.game, tr, trc, ''.join(exe_tr.values()) + ''.join(buttons.values()))
    os.makedirs(os.path.join(ROOT, 'work'), exist_ok=True)
    img.save(os.path.join(ROOT, 'work', 'jpfont_preview.png'))
    n = gamedat_patch.install(a.game, files)
    if exe_tr:
        exe_patch.install(a.game, exe_tr, buttons)
    print(f'{n} ファイルを差し替えました（訳文 {len(tr)} + {len(trc)} + exe {len(exe_tr)} + ボタン名 {len(buttons)} 件）')


if __name__ == '__main__':
    main()
