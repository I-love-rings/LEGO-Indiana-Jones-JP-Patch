LEGO Indiana Jones: The Original Adventures 日本語化パッチ（非公式）
=====================================================================

PC 版「LEGO® Indiana Jones™: The Original Adventures」（Amazon Games 版）のメニューやヒントなどを日本語で表示する
非公式パッチです。Amazon Games 版で動作を確認しています（Steam 版などには対応していません）。

日本語の Windows でタイトル画面などが □ だらけ（文字化け）になる問題もあわせて直します。

■ 使い方
  1. この zip を好きな場所に全て展開します。
  2. ゲームを終了した状態で INDY_JP_Patch.exe を実行します。
     管理者の確認（ユーザーアカウント制御）が出るので「はい」を選びます。
  3. 「1」を入力して Enter。
     ゲームフォルダ（各ドライブの Amazon Games\Library\LEGO Indiana Jones - The Original）は自動で探します。
     見つからないときは、LEGOIndy.exe があるフォルダのパスを入力してください。
  4. ゲームを起動すると日本語で表示されます。

■ 元に戻す
  「アンインストール.bat」を実行するか、INDY_JP_Patch.exe で「2」を選びます。
  GAME.DAT と LEGOIndy.exe が元どおりになります。
  （文字化け対策の言語設定は残します。消すとタイトル画面などが □ だらけに戻るためです）

■ しくみ
  ・言語設定: レジストリ HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\LucasArts\IndianaJones_TOA の
    LanguageVal を英語（1033）にします。この値が無いと、ゲームは Windows の言語（日本語）を選び、
    ゲームに日本語の文字が無いため □ だらけになります。
  ・GAME.DAT: 利用者の PC の GAME.DAT から文章（english.txt / american.txt / trc.csv）とフォントを読み込み、
    日本語の訳文と日本語の文字を加えたものを GAME.DAT の末尾に追記します。
    元のデータ部分は一切書き換えず、目次の位置（先頭 8 バイト）だけを書き換えます。
  ・LEGOIndy.exe: 元の exe を LEGOIndy.exe.jpbak として保存し、次の点を直した exe を書き込みます。
      - 設定メニューと操作設定画面の文字を日本語にする
      - 日本語の文字を加えて大きくなったフォントを読み込めるようにする
      - 日本語のキャラクター名が長くて落ちる箇所を直す
  ・このパッチにはゲーム本体のファイルや英語の原文は含まれていません。
  ・ゲームのアップデートなどで GAME.DAT や LEGOIndy.exe が変わった場合は、もう一度インストールしてください。

■ 注意
  ・カスタマイズキャラの名前は英字で入力する仕組みのため、初期名は英語（Stranger 1 など）のままです。
  ・メインメニューの「近日公開」は、予告映像のファイルが Amazon Games 版に入っていないため、選んでもタイトルに戻ります
    （日本語化とは関係ありません）。
  ・スタッフクレジットとキーボードのキー名は英語のままです。
  ・訳文は AI（Claude）で作成し、ゲーム内で一部を確認したものです。不自然な訳があるかもしれません。
  ・非公式パッチです。権利者とは関係ありません。利用は自己責任でお願いします。

■ ライセンス
  ・パッチのプログラムと訳文: MIT License（LICENSE.txt）
  ・日本語の文字: BIZ UDPGothic（SIL Open Font License 1.1、fonts/OFL.txt）
