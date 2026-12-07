"""GAME.DAT から英語原文を抽出 → work/en_strings.json（配布しない）。
{id: {"en": 英語, "section": 直前の見出しコメント, "note": 行末コメント}}（american.txt の上書きを "us" に）"""
import json
import os
import re
import sys

import gamedat_patch
from make_patch import DEFAULT_GAME

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
LINE = re.compile(r'^(\d+)\s+(?:pc\s+)?"([^"]*)"\s*(?:;(.*))?$')


def parse(b):
    out, sec = {}, ''
    for line in b.decode('utf-8-sig').splitlines():
        s = line.strip()
        if s.startswith(';'):
            t = s.lstrip(';').strip()
            if t:
                sec = t
            continue
        m = LINE.match(s)
        if m:
            out[m.group(1)] = {'en': m.group(2), 'section': sec, 'note': (m.group(3) or '').strip()}
    return out


def main():
    game = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_GAME
    o = gamedat_patch.read_original(game, [r'stuff\text\english.txt', r'stuff\text\american.txt'])
    en = parse(o[r'stuff\text\english.txt'])
    us = parse(o[r'stuff\text\american.txt'])
    for k, v in us.items():
        en.setdefault(k, {'en': v['en'], 'section': v['section'], 'note': ''})['us'] = v['en']
    os.makedirs(os.path.join(ROOT, 'work'), exist_ok=True)
    with open(os.path.join(ROOT, 'work', 'en_strings.json'), 'w', encoding='utf-8') as f:
        json.dump(en, f, ensure_ascii=False, indent=1)
    print(len(en), 'strings')


if __name__ == '__main__':
    main()
