# LEGO Indiana Jones: The Original Adventures 日本語化パッチ（非公式）

PC 版「LEGO Indiana Jones: The Original Adventures」（Amazon Games 版）のメニュー・ヒントなどを日本語で表示する非公式パッチです。
配布用の zip は [Releases](../../releases) から入手できます（使い方は zip 内の README.txt）。
このリポジトリにはゲーム本体のファイルや英語原文は含まれていません。

## しくみ（調査結果）

| 項目 | 内容 |
|---|---|
| 言語の選び方 | `HKLM\SOFTWARE\WOW6432Node\LucasArts\IndianaJones_TOA` の `LanguageVal`。無いと Windows の言語（日本語）になり、□ だらけになる。英語（1033）にしておく（インストーラが書き込む） |
| DAT | GAME.DAT / RAIDERS / TEMPLE / CRUSADE.DAT。目次形式 -2。先頭 u32 = ~((目次位置 - 0x100) >> 8)。`tools/ttdat.py` |
| ゲーム内の日本語 | `stuff\text\japanese.txt` と `ps2_font_j*.fnt` は前作 LEGO Star Wars II の残骸。Indy の日本語データは無い |
| 文章 | `stuff\text\english.txt`（UTF-8 BOM, CRLF, `ID<空白>"文"`）576 項目、`american.txt` は上書き分、`trc.csv`（UTF-16, GEN_/PC_ 行がPCで使われる）|
| PC メニュー | exe 内の英語表 2 つ（各 38 項目、UTF-8）。`.rdata` 末尾の空きに訳文を置き、ポインタを差し替える（`tools/exe_patch.py`）|
| フォント | `stuff\text\font_pc.fnt`（`tools/fnt.py`）。和文字は BIZ UDPGothic Bold（OFL 版）で描き、512 幅の原本テクスチャの右に連結（2048×1024, DXT5）|
| 読み込み | バラのファイルは読まれない → GAME.DAT 末尾に追記し目次だけ差し替え（`tools/gamedat_patch.py`）。元に戻すと完全一致 |
| 改行 | 半角スペースの位置で折り返す（前作の公式日本語と同じく、文節の区切りにスペースを入れる）|

## 注意（ハマりどころ）

- `english.txt` には `1270 pc "Control Setup"` のように ID と文の間に `pc` が入る行がある（操作設定画面）。
- 操作設定画面の左列のボタン名（Left Stick Left など）は exe の `.data` にある言語別の表
  （各 56 項目の u32 文字列 VA。英語はファイル位置 0x51cd70、0x51ce50 は短縮名、以降 仏・伊・独・西・デンマーク・ポーランド・露・チェコ）。
  訳は `translation/buttons_ja.tsv`（表の番号・原文ハッシュ → 訳）。exe の .rdata の空きでは足りないので、
  `exe_patch.py` は末尾の署名を外して `.jptext` セクションを足し、訳文はすべてそこに置く。
- キャラクター名は 0x5b1990 で呼び出し元のスタック上の領域に strcpy される。カスタマイズ画面（0x64c320）の領域は
  16 バイトしかなく、UTF-8 の日本語名（「見知らぬ人 1」= 17 バイト）であふれて GS チェック（0xc0000409）で落ちた。
  `exe_patch.py` の NAME_BUF_PATCHES で、0x64c・0x499・0x4dfb の 3 か所のコピー先を .jptext 内の 256 バイトの固定領域に付け替えている
  （.jptext は読み書き可）。
- カスタマイズキャラの初期名は `"%s %i"`（text 85 + 番号）で 0x38 バイト間隔の構造体の +0x14（15 文字まで）に sprintf され、
  名前の編集は 1 バイトずつ英字を選ぶ方式なので、text 85 は英語の「Stranger」のままにしている。
- `"%s %i"` で組み立てる他の文（Chapter 60・Game 700・Parcel 80・GEN_SLOT）の書き込み先は 32〜256 バイトあり、日本語でも収まる。
- exe の 0x96f8c8 にある Yes/No・セーブ関係の英語の表（62 項目）は、起動時に trc.csv の GEN_ 行で上書きされるので訳さなくてよい。
- exe はフォントの DDS サイズを 0x200000（2MB）固定でテクスチャ生成に渡している
  （VA 0x703b3a / ファイル 0x303b3a `c7 40 78 00 00 20 00`）。2MB を超えると生成に失敗して落ちる
  （例外 0xc0000005, オフセット 0x2bcce1）。`exe_patch.py` でこの値を 16MB に書き換えている。
- テクスチャの高さが 2 の累乗でないと読み込み時に拡大されて字が崩れる。
  そのため 2048×1024・ミップ 8 段（2 の累乗）で作る。`build_font.MAX_FNT_SIZE` で上限を検査。
- 字形数 743 までは動作確認済み。

## 使い方（開発用）

```powershell
cd tools
python extract_text.py      # 英語原文 → work/en_strings.json（配布しない）
python make_patch.py        # 自分のゲームに適用（GAME.DAT 追記 + LEGOIndy.exe 差し替え。exe は LEGOIndy.exe.jpbak に退避）
python make_patch.py --uninstall
python make_release.py --version 1.0.0   # 配布用/INDY_JP_Patch_v1.0.0（.zip）を作る
```

配布用インストーラ: `installer/Installer.cs`（.NET Framework 4 の csc でビルド、`installer/app.manifest` で管理者権限）。
`tools/` の Python と同じ処理で、インストール結果は `make_patch.py` と 1 バイトも違わない（GAME.DAT・LEGOIndy.exe の SHA1 で確認済み）。
言語設定 `LanguageVal` = 1033 も書く（初期状態の □ 文字化け対策。アンインストールでも残す）。
対応する exe は SHA1 で判定（Amazon Games 版 `c56c1414…` のみ）。配布データは訳文と原文の SHA1 先頭 10 桁だけで、英語原文は含まない。
利用者向けの説明: `docs/README_dist.txt`（配布 zip の README.txt）。

訳文: `translation/ja.json`（english.txt。`{ID: {src: 原文 SHA1 先頭 10 桁, ja: 訳}}`）、`translation/trc_ja.tsv`（trc.csv。ラベル・原文ハッシュ・訳）、
`translation/buttons_ja.tsv`（ボタン名）、`translation/exe_ja.tsv`（exe のメニュー。ID・訳）。
`make_release.py` はゲームのファイルを使わないので、`v*` タグを push すると GitHub Actions がリリースを作る（`.github/workflows/release.yml`）。
用語: New Game＝ニューゲーム、Treasure（スタッド）＝お宝、Artefact＝秘宝、Parcel＝小包。

## 未対応

- クレジット（`*_credits.txt`）は英語のまま
