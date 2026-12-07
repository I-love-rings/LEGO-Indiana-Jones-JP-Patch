#!/usr/bin/env python3
"""配布用パッチを作ります（ゲームのファイルは使わないので GitHub Actions でも動く）。

  python make_release.py [--version 1.0.0]

出力: 配布用/INDY_JP_Patch_v<版>/ と 同名の .zip
  INDY_JP_Patch.exe              インストーラ（installer/Installer.cs を .NET Framework 4 の csc でビルド。管理者権限で動く）
  アンインストール.bat
  patch_data/text_ja.tsv         english.txt / american.txt の訳（ID・原文ハッシュ・訳文）
  patch_data/trc_ja.tsv          trc.csv の訳（ラベル・原文ハッシュ・訳文）
  patch_data/exe_ja.tsv          LEGOIndy.exe のメニューの訳（ID・訳文）
  patch_data/buttons_ja.tsv      LEGOIndy.exe のボタン名の訳（表の番号・原文ハッシュ・訳文）
  patch_data/jpfont.bin          BIZ UDPGothic Bold（OFL 版）で描いた和文字（DXT5）
  README.txt / LICENSE.txt / fonts/OFL.txt

ゲーム本体のファイルや英語原文は含みません（インストーラが利用者の PC で GAME.DAT と exe を読み、日本語化する）。
和文字の集合は make_patch.py と同じにする（インストーラの結果が make_patch.py と 1 バイトも違わないことを確認できるように）。
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import build_font  # noqa: E402
import exe_patch  # noqa: E402
from make_patch import load_tsv  # noqa: E402

CSC = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
EXE_NAME = 'INDY_JP_Patch.exe'


def check_tsv_value(s):
    if '\t' in s or '\n' in s or '\r' in s:
        raise ValueError('訳文にタブ・改行が含まれています: ' + s)
    return s


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--version', default='1.0.0')
    a = ap.parse_args()

    name = f'INDY_JP_Patch_v{a.version}'
    out_root = os.path.join(ROOT, '配布用')
    out = os.path.join(out_root, name)
    if os.path.exists(out):
        shutil.rmtree(out)
    os.makedirs(os.path.join(out, 'patch_data'))
    os.makedirs(os.path.join(out, 'fonts'))
    pd = os.path.join(out, 'patch_data')

    # english.txt の訳（translation/ja.json: {ID: {src: 原文ハッシュ, ja: 訳}}）
    with open(os.path.join(ROOT, 'translation', 'ja.json'), encoding='utf-8') as f:
        ja = {k: v for k, v in json.load(f).items() if v.get('ja')}
    with open(os.path.join(pd, 'text_ja.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('# id\tsrc(sha1 先頭10桁)\tja\n')
        for k in sorted(ja, key=int):
            f.write(f'{k}\t{ja[k]["src"]}\t{check_tsv_value(ja[k]["ja"])}\n')

    # trc.csv の訳・ボタン名の訳（どちらも キー・原文ハッシュ・訳）
    trc = load_tsv('trc_ja.tsv', with_src=True)
    buttons = load_tsv('buttons_ja.tsv', with_src=True)
    for fn, items in (('trc_ja.tsv', trc), ('buttons_ja.tsv', buttons)):
        with open(os.path.join(pd, fn), 'w', encoding='utf-8', newline='\n') as f:
            f.write('# label\tsrc(sha1 先頭10桁)\tja\n' if fn == 'trc_ja.tsv' else '# index\tsrc(sha1 先頭10桁)\tja\n')
            for k, (src, v) in items.items():
                f.write(f'{k}\t{src}\t{check_tsv_value(v)}\n')

    # exe のメニュー
    exe_tr = exe_patch.load_tsv(os.path.join(ROOT, 'translation', 'exe_ja.tsv'))
    with open(os.path.join(pd, 'exe_ja.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('# id\tja\n')
        for k in sorted(exe_tr):
            f.write(f'{k}\t{check_tsv_value(exe_tr[k])}\n')

    # 和文字（make_patch.py と同じ文字集合）
    chars = set(''.join(v['ja'] for v in ja.values()) + ''.join(v for _, v in trc.values())
                + ''.join(exe_tr.values()) + ''.join(v for _, v in buttons.values()))
    jp, img, is_ofl = build_font.render_jpfont(chars, allow_system=False)
    with open(os.path.join(pd, 'jpfont.bin'), 'wb') as f:
        f.write(jp)
    print(f'訳文 {len(ja)} + {len(trc)} + exe {len(exe_tr)} + ボタン名 {len(buttons)} 件 / 和文字 {len(chars)} 字 / 領域 {img.size}')

    exe = os.path.join(out, EXE_NAME)
    r = subprocess.run([CSC, '/nologo', '/codepage:65001', '/optimize+', '/target:exe', '/out:' + exe,
                        '/win32manifest:' + os.path.join(ROOT, 'installer', 'app.manifest'),
                        os.path.join(ROOT, 'installer', 'Installer.cs')], capture_output=True)
    if r.returncode != 0:
        sys.exit(r.stdout.decode('cp932', 'replace') + r.stderr.decode('cp932', 'replace'))

    with open(os.path.join(out, 'アンインストール.bat'), 'w', encoding='cp932', newline='\r\n') as f:
        f.write('@echo off\r\n"%~dp0' + EXE_NAME + '" /u\r\n')
    shutil.copy(os.path.join(ROOT, 'docs', 'README_dist.txt'), os.path.join(out, 'README.txt'))
    shutil.copy(os.path.join(ROOT, 'LICENSE'), os.path.join(out, 'LICENSE.txt'))
    shutil.copy(os.path.join(ROOT, 'fonts', 'OFL.txt'), os.path.join(out, 'fonts', 'OFL.txt'))

    zp = out + '.zip'
    with zipfile.ZipFile(zp, 'w', zipfile.ZIP_DEFLATED) as z:
        for base, _, names in os.walk(out):
            for nm in names:
                full = os.path.join(base, nm)
                z.write(full, os.path.join(name, os.path.relpath(full, out)))
    print('作成しました: ' + zp)


if __name__ == '__main__':
    main()
