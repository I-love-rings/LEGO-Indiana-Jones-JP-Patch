// LEGO Indiana Jones: The Original Adventures 日本語化パッチ インストーラ
// .NET Framework 4 の csc.exe でビルド（外部ライブラリ不要。app.manifest で管理者権限）。
// 処理内容は tools/ 以下の Python 実装（ttdat.py, gamedat_patch.py, fnt.py, build_font.py,
// exe_patch.py, make_patch.py）と同じで、結果も 1 バイト単位で一致する。
//
// 1. 言語設定 HKLM\SOFTWARE\(WOW6432Node\)LucasArts\IndianaJones_TOA\LanguageVal を英語（1033）にする
//    （無いと Windows の言語＝日本語を選び、タイトル画面などが □ だらけになる）
// 2. GAME.DAT の末尾に日本語化ファイルを追記し、先頭 8 バイト（目次の位置）だけを書き換える
//    （元のデータは書き換えないので、アンインストールで完全に元に戻る）
// 3. LEGOIndy.exe を LEGOIndy.exe.jpbak に退避し、メニューの訳・フォントの大きさの上限・名前の領域を直した exe を書く
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

static class Program
{
    const string TITLE = "LEGO Indiana Jones: The Original Adventures 日本語化パッチ";
    const string GAME_EXE = "LEGOIndy.exe";
    const string EXE_BAK = "LEGOIndy.exe.jpbak";
    const string PROCESS = "LEGOIndy";
    // 対応している LEGOIndy.exe（Amazon Games 版）
    static readonly string[] EXE_SHA1 = { "c56c1414e936aca68c91d62b88a8b0a869839483" };
    static readonly string[] TEXTS = { @"stuff\text\english.txt", @"stuff\text\american.txt" };
    const string TRC = @"stuff\text\trc.csv";
    const string FONT = @"stuff\text\font_pc.fnt";
    static readonly byte[] PATCH_MAGIC = Encoding.ASCII.GetBytes("INDYJPPATCH\0");
    const string REG_KEY = @"SOFTWARE\LucasArts\IndianaJones_TOA";
    const int LANG_ENGLISH = 1033;

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(TITLE);
        Console.WriteLine(new string('-', 60));
        bool uninstall = args.Any(a => a == "/u" || a == "-u" || a == "--uninstall");
        bool quiet = args.Any(a => a == "/q" || a == "-q");
        string gameArg = args.FirstOrDefault(a => !a.StartsWith("/") && !a.StartsWith("-"));
        try
        {
            string game = FindGame(gameArg, quiet);
            if (game == null) { Pause(quiet); return 1; }
            Console.WriteLine("ゲームフォルダ: " + game);
            if (!uninstall && !quiet)
            {
                Console.WriteLine();
                Console.WriteLine("  1) 日本語化する（再インストールも同じ）");
                Console.WriteLine("  2) 元に戻す（アンインストール）");
                Console.Write("番号を入力して Enter: ");
                string s = (Console.ReadLine() ?? "").Trim();
                if (s == "2") uninstall = true;
                else if (s != "1") { Console.WriteLine("中止しました。"); Pause(quiet); return 1; }
            }
            if (System.Diagnostics.Process.GetProcessesByName(PROCESS).Length > 0)
                throw new Exception("ゲームが起動中です。終了してから実行してください。");
            if (uninstall)
            {
                bool a = GameDat.Uninstall(Path.Combine(game, "GAME.DAT"));
                bool b = ExePatch.Uninstall(game);
                Console.WriteLine(a || b ? "元に戻しました。" : "日本語化は適用されていません。");
                Console.WriteLine("（言語設定は英語のままにしています。消すとタイトル画面などが文字化けします）");
            }
            else
            {
                Install(game);
                Console.WriteLine();
                Console.WriteLine("日本語化が完了しました。ゲームを起動してください。");
            }
            Pause(quiet);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("エラー: " + ex.Message);
            Pause(quiet);
            return 2;
        }
    }

    static void Pause(bool quiet)
    {
        if (quiet) return;
        Console.WriteLine("Enter キーで終了します。");
        Console.ReadLine();
    }

    static string HereDir() { return AppDomain.CurrentDomain.BaseDirectory; }

    static bool IsGameDir(string d)
    {
        return !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "GAME.DAT")) && File.Exists(Path.Combine(d, GAME_EXE));
    }

    static string FindGame(string arg, bool quiet)
    {
        var cands = new List<string>();
        if (!string.IsNullOrEmpty(arg)) cands.Add(arg);
        cands.Add(HereDir());
        cands.Add(Path.GetDirectoryName(HereDir().TrimEnd('\\')) ?? "");
        foreach (var drv in DriveInfo.GetDrives())
        {
            if (drv.DriveType != DriveType.Fixed) continue;
            cands.Add(Path.Combine(drv.Name, @"Amazon Games\Library\LEGO Indiana Jones - The Original"));
        }
        foreach (var c in cands)
            if (IsGameDir(c)) return Path.GetFullPath(c);
        if (quiet) { Console.WriteLine("ゲームフォルダが見つかりません。"); return null; }
        Console.WriteLine("ゲームフォルダ（" + GAME_EXE + " があるフォルダ）が見つかりませんでした。");
        Console.Write("フォルダのパスを入力して Enter: ");
        string p = (Console.ReadLine() ?? "").Trim().Trim('"');
        if (IsGameDir(p)) return Path.GetFullPath(p);
        Console.WriteLine("GAME.DAT と " + GAME_EXE + " が見つかりません: " + p);
        return null;
    }

    // ------------------------------------------------------------------ install
    static void Install(string game)
    {
        string data = Path.Combine(HereDir(), "patch_data");
        foreach (var n in new[] { "text_ja.tsv", "trc_ja.tsv", "exe_ja.tsv", "buttons_ja.tsv", "jpfont.bin" })
            if (!File.Exists(Path.Combine(data, n)))
                throw new Exception("patch_data フォルダ（" + n + "）が見つかりません。zip を全て展開してください。");

        string datPath = Path.Combine(game, "GAME.DAT");
        byte[] exeOrig = ExePatch.ReadOriginal(game); // 対応していない exe ならここで止める（何も変更しない）

        GameDat.Uninstall(datPath); // 必ず元の状態から
        var dat = new Dat(datPath);
        Console.WriteLine("GAME.DAT を読み込みました（{0} ファイル）", dat.ByName.Count);

        var files = new Dictionary<string, byte[]>();
        var text = LoadTsv3(Path.Combine(data, "text_ja.tsv"));
        var ok = new HashSet<string>();
        int used, stale;
        files[TEXTS[0]] = ApplyText(dat.Read(TEXTS[0]), text, true, ok, out used, out stale);
        Console.WriteLine("english.txt: 訳文 {0} 件を適用", used);
        if (stale > 0) Console.WriteLine("  （ゲーム側の原文が異なるため使わなかった訳: {0} 件）", stale);
        files[TEXTS[1]] = ApplyText(dat.Read(TEXTS[1]), text, false, ok, out used, out stale);
        Console.WriteLine("american.txt: 訳文 {0} 件を適用", used);

        var trc = LoadTsv3(Path.Combine(data, "trc_ja.tsv"));
        files[TRC] = ApplyTrc(dat.Read(TRC), trc, out used, out stale);
        Console.WriteLine("trc.csv: 訳文 {0} 件を適用", used);
        if (stale > 0) Console.WriteLine("  （ゲーム側の原文が異なるため使わなかった訳: {0} 件）", stale);

        files[FONT] = Fnt.Compose(dat.Read(FONT), File.ReadAllBytes(Path.Combine(data, "jpfont.bin")));
        Console.WriteLine("font_pc.fnt: 日本語の文字を追加");

        GameDat.Install(datPath, dat, files);
        Console.WriteLine("GAME.DAT に日本語化データを追加しました（元のデータは変更していません）。");

        var exeTr = new SortedDictionary<int, string>();
        foreach (var p in LoadLines(Path.Combine(data, "exe_ja.tsv"))) exeTr[int.Parse(p[0])] = Unescape(p[1]);
        var btn = LoadTsv3(Path.Combine(data, "buttons_ja.tsv"));
        try
        {
            ExePatch.Install(game, exeOrig, exeTr, btn);
        }
        catch
        {
            GameDat.Uninstall(datPath);
            throw;
        }
        Console.WriteLine(GAME_EXE + " を日本語化しました（元の exe は " + EXE_BAK + " に保存）。");

        SetLanguage();
        Console.WriteLine("ゲームの言語設定を英語（" + LANG_ENGLISH + "）にしました（タイトル画面の文字化け対策）。");
    }

    static void SetLanguage()
    {
        // 32 ビットのゲームなので 32 ビット側（64 ビット Windows では WOW6432Node）に書く
        using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
        {
            using (var r = hk.OpenSubKey(REG_KEY))
                if (r != null && r.GetValue("LanguageVal") is int && (int)r.GetValue("LanguageVal") == LANG_ENGLISH) return;
        }
        using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
        using (var k = hk.CreateSubKey(REG_KEY))
        {
            if (k == null) throw new Exception("レジストリに書き込めません（管理者として実行してください）");
            k.SetValue("LanguageVal", LANG_ENGLISH, RegistryValueKind.DWord);
        }
    }

    // ------------------------------------------------------------------ translation files
    static IEnumerable<string[]> LoadLines(string path)
    {
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            yield return line.Split('\t');
        }
    }

    class TrItem { public string Src; public string Ja; }

    // key \t src(sha1 先頭10桁) \t ja
    static Dictionary<string, TrItem> LoadTsv3(string path)
    {
        var d = new Dictionary<string, TrItem>();
        foreach (var p in LoadLines(path))
            if (p.Length >= 3) d[p[0]] = new TrItem { Src = p[1], Ja = Unescape(p[2]) };
        return d;
    }

    static string Unescape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char c = s[++i];
                sb.Append(c == 'n' ? '\n' : c == 'r' ? '\r' : c == 't' ? '\t' : c);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    static string SrcHash(string en)
    {
        using (var sha = SHA1.Create())
        {
            var h = sha.ComputeHash(Encoding.UTF8.GetBytes(en));
            return BitConverter.ToString(h).Replace("-", "").ToLowerInvariant().Substring(0, 10);
        }
    }

    // ------------------------------------------------------------------ english.txt / american.txt
    // UTF-8 BOM, CRLF。「ID<空白>"文"」または「ID pc "文"」。書式（空白・行末コメント）は保つ
    static readonly Regex LINE = new Regex("^(\\d+)(\\s+(?:pc\\s+)?)\"([^\"]*)\"(.*)$");

    static byte[] ApplyText(byte[] src, Dictionary<string, TrItem> tr, bool english, HashSet<string> ok, out int used, out int stale)
    {
        used = stale = 0;
        int skip = src.Length >= 3 && src[0] == 0xef && src[1] == 0xbb && src[2] == 0xbf ? 3 : 0;
        string text = new UTF8Encoding(false).GetString(src, skip, src.Length - skip);
        var lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            var m = LINE.Match(lines[i]);
            if (!m.Success) continue;
            string id = m.Groups[1].Value;
            TrItem it;
            if (!tr.TryGetValue(id, out it)) continue;
            if (english)
            {
                if (it.Src != SrcHash(m.Groups[3].Value)) { stale++; continue; }
                ok.Add(id);
            }
            else if (!ok.Contains(id)) continue;  // american.txt は english.txt で原文が一致した ID だけ
            lines[i] = m.Groups[1].Value + m.Groups[2].Value + "\"" + it.Ja + "\"" + m.Groups[4].Value;
            used++;
        }
        var body = new UTF8Encoding(false).GetBytes(string.Join("\r\n", lines));
        return new byte[] { 0xef, 0xbb, 0xbf }.Concat(body).ToArray();
    }

    // ------------------------------------------------------------------ trc.csv
    // UTF-16 LE BOM, CRLF。値は "" で囲み、空欄は囲まない。ENGLISH（1 列目）と AMERICAN（6 列目）を置き換える
    static byte[] ApplyTrc(byte[] src, Dictionary<string, TrItem> tr, out int used, out int stale)
    {
        used = stale = 0;
        int skip = src.Length >= 2 && src[0] == 0xff && src[1] == 0xfe ? 2 : 0;
        string text = Encoding.Unicode.GetString(src, skip, src.Length - skip);
        var lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("\"")) continue;
            var r = ParseCsvLine(lines[i]);
            TrItem it;
            if (r.Count < 7 || !tr.TryGetValue(r[0], out it)) continue;
            if (it.Src != SrcHash(r[1])) { stale++; continue; }
            r[1] = r[6] = it.Ja;
            lines[i] = string.Join(",", r.Select(f => f.Length > 0 ? "\"" + f + "\"" : ""));
            used++;
        }
        var body = Encoding.Unicode.GetBytes(string.Join("\r\n", lines));
        return new byte[] { 0xff, 0xfe }.Concat(body).ToArray();
    }

    static List<string> ParseCsvLine(string s)
    {
        // Python csv.reader（既定の方言）と同じ解釈
        var row = new List<string>();
        int i = 0, n = s.Length;
        while (true)
        {
            var f = new StringBuilder();
            if (i < n && s[i] == '"')
            {
                i++;
                while (i < n)
                {
                    if (s[i] == '"')
                    {
                        if (i + 1 < n && s[i + 1] == '"') { f.Append('"'); i += 2; }
                        else { i++; break; }
                    }
                    else f.Append(s[i++]);
                }
                while (i < n && s[i] != ',') f.Append(s[i++]);
            }
            else
            {
                while (i < n && s[i] != ',') f.Append(s[i++]);
            }
            row.Add(f.ToString());
            if (i < n && s[i] == ',') { i++; continue; }
            break;
        }
        return row;
    }

    // ------------------------------------------------------------------ DAT
    static uint Crc(string path)
    {
        uint h = 0x811c9dc5;
        foreach (char ch in path.ToUpperInvariant().Replace('/', '\\'))
        {
            h ^= (byte)ch;
            h = unchecked(h * 0x199933u);
        }
        return h;
    }

    static long DecodeHead(uint v) { return (v & 0x80000000) != 0 ? ((long)(v ^ 0xffffffff) << 8) + 0x100 : v; }
    static uint EncodeHead(long off) { return (uint)((off - 0x100) >> 8) ^ 0xffffffff; }

    class Entry { public int Pos; public long Off; public uint ZSize, Size; }

    class Dat
    {
        public string PathName;
        public byte[] Info;
        public Dictionary<string, Entry> ByName = new Dictionary<string, Entry>();

        public Dat(string path)
        {
            PathName = path;
            using (var f = File.OpenRead(path))
            {
                var br = new BinaryReader(f);
                uint v = br.ReadUInt32(), infoSize = br.ReadUInt32();
                f.Position = DecodeHead(v);
                Info = br.ReadBytes((int)infoSize);
            }
            var info = Info;
            int ver = BitConverter.ToInt32(info, 0);
            if (ver != -2) throw new Exception("対応していない GAME.DAT です（形式 " + ver + "）");
            int n = BitConverter.ToInt32(info, 4);
            var entries = new List<Entry>();
            for (int i = 0; i < n; i++)
            {
                int p = 8 + 16 * i;
                entries.Add(new Entry
                {
                    Pos = p,
                    Off = (long)BitConverter.ToUInt32(info, p) << 8,
                    ZSize = BitConverter.ToUInt32(info, p + 4),
                    Size = BitConverter.ToUInt32(info, p + 8),
                });
            }
            int q = 8 + 16 * n;
            int nn = BitConverter.ToInt32(info, q); q += 4;
            var nodes = new int[nn, 3];
            for (int i = 0; i < nn; i++)
            {
                nodes[i, 0] = BitConverter.ToInt16(info, q + 8 * i);
                nodes[i, 1] = BitConverter.ToInt16(info, q + 8 * i + 2);
                nodes[i, 2] = BitConverter.ToInt32(info, q + 8 * i + 4);
            }
            q += 8 * nn;
            int ssz = BitConverter.ToInt32(info, q); q += 4;
            int st = q; q += ssz;
            var crcIdx = new Dictionary<uint, int>();
            for (int i = 0; i < n; i++) crcIdx[BitConverter.ToUInt32(info, q + 4 * i)] = i;
            var latin1 = Encoding.GetEncoding(28591);
            var paths = new string[nn];
            string full = "";
            for (int i = 0; i < nn; i++)
            {
                int no = nodes[i, 2];
                string name = "";
                if (no >= 0) { int e2 = no; while (info[st + e2] != 0) e2++; name = latin1.GetString(info, st + no, e2 - no); }
                if (nodes[i, 1] != 0) full = paths[nodes[i, 1]];
                paths[i] = full;
                if (nodes[i, 0] > 0) { if (name.Length > 0) full = full + name + "\\"; }
                else
                {
                    string nm = full + name;
                    int idx;
                    if (crcIdx.TryGetValue(Crc(nm), out idx)) ByName[nm.ToLowerInvariant()] = entries[idx];
                }
            }
        }

        public bool Has(string name) { return ByName.ContainsKey(name.ToLowerInvariant()); }

        public byte[] Read(string name)
        {
            Entry e;
            if (!ByName.TryGetValue(name.ToLowerInvariant(), out e)) throw new Exception("GAME.DAT に " + name + " がありません");
            using (var f = File.OpenRead(PathName))
            {
                f.Position = e.Off;
                var buf = new byte[e.ZSize];
                int got = 0;
                while (got < buf.Length) { int r = f.Read(buf, got, buf.Length - got); if (r <= 0) break; got += r; }
                if (got != buf.Length || e.ZSize != e.Size || (buf.Length >= 4 && Encoding.ASCII.GetString(buf, 0, 4) == "LZ2K"))
                    throw new Exception(name + " を読めません（想定外の GAME.DAT です）");
                return buf;
            }
        }
    }

    static bool StartsWith(byte[] a, byte[] b)
    {
        if (a.Length < b.Length) return false;
        for (int i = 0; i < b.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static class GameDat
    {
        const int BLOCK = 256;

        public static bool Uninstall(string path)
        {
            long origSize; byte[] hdr;
            using (var f = File.OpenRead(path))
            {
                var br = new BinaryReader(f);
                long off = DecodeHead(br.ReadUInt32());
                if (off < BLOCK || off > f.Length) return false;
                f.Position = off - BLOCK;
                var blk = br.ReadBytes(BLOCK);
                if (!StartsWith(blk, PATCH_MAGIC)) return false;
                origSize = BitConverter.ToInt64(blk, 12);
                hdr = blk.Skip(20).Take(8).ToArray();
            }
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Write))
            {
                f.Position = 0;
                f.Write(hdr, 0, 8);
                f.SetLength(origSize);
            }
            return true;
        }

        public static void Install(string path, Dat dat, Dictionary<string, byte[]> files)
        {
            byte[] origHdr = new byte[8];
            using (var f = File.OpenRead(path)) f.Read(origHdr, 0, 8);
            long origSize = new FileInfo(path).Length;
            byte[] info = (byte[])dat.Info.Clone();
            var items = files.Select(kv => new KeyValuePair<string, byte[]>(kv.Key.ToLowerInvariant(), kv.Value))
                             .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
            foreach (var kv in items) if (!dat.Has(kv.Key)) throw new Exception("GAME.DAT に " + kv.Key + " がありません");
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
                {
                    f.Position = f.Length;
                    Pad(f);
                    foreach (var kv in items)
                    {
                        long off = f.Position;
                        f.Write(kv.Value, 0, kv.Value.Length);
                        Pad(f);
                        int p = dat.ByName[kv.Key].Pos;
                        BitConverter.GetBytes((uint)(off >> 8)).CopyTo(info, p);
                        BitConverter.GetBytes((uint)kv.Value.Length).CopyTo(info, p + 4);
                        BitConverter.GetBytes((uint)kv.Value.Length).CopyTo(info, p + 8);
                        BitConverter.GetBytes(0u).CopyTo(info, p + 12);
                    }
                    var blk = new byte[BLOCK];
                    PATCH_MAGIC.CopyTo(blk, 0);
                    BitConverter.GetBytes(origSize).CopyTo(blk, 12);
                    origHdr.CopyTo(blk, 20);
                    f.Write(blk, 0, blk.Length);
                    long infoOff = f.Position;
                    f.Write(info, 0, info.Length);
                    f.Position = 0;
                    f.Write(BitConverter.GetBytes(EncodeHead(infoOff)), 0, 4);
                    f.Write(BitConverter.GetBytes((uint)info.Length), 0, 4);
                }
                var chk = new Dat(path);
                foreach (var kv in items)
                    if (!chk.Read(kv.Key).SequenceEqual(kv.Value)) throw new Exception("書き込み後の検証に失敗しました: " + kv.Key);
            }
            catch
            {
                // 失敗したら元に戻す
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Write))
                {
                    f.Position = 0;
                    f.Write(origHdr, 0, 8);
                    f.SetLength(origSize);
                }
                throw;
            }
        }

        static void Pad(Stream f)
        {
            int pad = (int)((256 - f.Position % 256) % 256);
            if (pad > 0) f.Write(new byte[pad], 0, pad);
        }
    }

    // ------------------------------------------------------------------ font (.fnt)
    // すべてリトルエンディアン。ポインタは「そのフィールド自身の位置からの相対値」（tools/fnt.py 参照）
    static class Fnt
    {
        const int ORIG_W = 512;
        const int MAX_FNT_SIZE = 0xF00000;

        static int I32(byte[] b, int p) { return BitConverter.ToInt32(b, p); }
        static int Rel(byte[] b, int p) { int v = I32(b, p); return v != 0 ? p + v : 0; }
        static void W32(byte[] b, int p, int v) { BitConverter.GetBytes(v).CopyTo(b, p); }
        static int Blocks(int v) { return Math.Max(1, (v + 3) / 4); }

        public static byte[] Compose(byte[] orig, byte[] jp)
        {
            // --- 元の .fnt
            byte[] head = orig.Take(0x60).ToArray();
            int ng = I32(orig, 0x1c), nm = I32(orig, 0x20);
            int gt = Rel(orig, 0x44), mt = Rel(orig, 0x48);
            if (gt != 0x60) throw new Exception("フォント形式が想定外です");
            var glyphs = new List<float[]>();
            for (int i = 0; i < ng; i++)
                glyphs.Add(new[] { BitConverter.ToSingle(orig, gt + 12 * i), BitConverter.ToSingle(orig, gt + 12 * i + 4), BitConverter.ToSingle(orig, gt + 12 * i + 8) });
            var map = new List<int[]>();   // (code, glyph)。原本には同じ文字の重複がある
            var cmap = new HashSet<int>();
            for (int i = 0, p = mt; i < nm; i++, p += 4)
            {
                int c = BitConverter.ToUInt16(orig, p), g = BitConverter.ToUInt16(orig, p + 2);
                if (c == 0xffff) break;
                map.Add(new[] { c, g });
                cmap.Add(c);
            }
            int ddsOff = Rel(orig, 0x08);
            int descOff = ddsOff - 0x80;
            byte[] desc = orig.Skip(descOff).Take(0x80).ToArray();
            int reloc = Rel(orig, 0x00);
            if (ddsOff + I32(desc, 0x44) != reloc) throw new Exception("フォント形式が想定外です（サイズ）");
            byte[] dds = orig.Skip(ddsOff).Take(reloc - ddsOff).ToArray();
            int nrel = I32(orig, reloc);
            var targets = new List<int>();
            for (int i = 0; i < nrel; i++) targets.Add(reloc + 4 + 4 * i + I32(orig, reloc + 4 + 4 * i));

            // --- jpfont.bin
            if (Encoding.ASCII.GetString(jp, 0, 8) != "INDYJPF1") throw new Exception("jpfont.bin が壊れています");
            int rw = I32(jp, 8), rh = I32(jp, 12), nl = I32(jp, 16), njg = I32(jp, 20);
            int q = 24;
            var jg = new List<int[]>();
            for (int i = 0; i < njg; i++, q += 12)
                jg.Add(new[] { I32(jp, q), BitConverter.ToUInt16(jp, q + 4), BitConverter.ToUInt16(jp, q + 6), BitConverter.ToUInt16(jp, q + 8) });
            var jlev = new List<byte[]>();
            for (int i = 0; i < nl; i++)
            {
                int n = I32(jp, q); q += 4;
                jlev.Add(jp.Skip(q).Take(n).ToArray()); q += n;
            }

            // --- テクスチャ合成（DXT5 のブロック単位）
            if (Encoding.ASCII.GetString(dds, 84, 4) != "DXT5") throw new Exception("フォントのテクスチャ形式が想定外です");
            uint flags = BitConverter.ToUInt32(dds, 8);
            int oh = I32(dds, 12), ow = I32(dds, 16);
            if (ow != ORIG_W) throw new Exception("フォントのテクスチャ幅が想定外です");
            int omips = (flags & 0x20000) != 0 ? Math.Max(1, I32(dds, 28)) : 1;
            var olev = new List<byte[]>();
            int op = 128;
            for (int k = 0; k < omips; k++)
            {
                int n = Blocks(Math.Max(1, ow >> k)) * Blocks(Math.Max(1, oh >> k)) * 16;
                olev.Add(dds.Skip(op).Take(n).ToArray()); op += n;
            }
            int nlev = Math.Min(omips, jlev.Count);
            int W = ow + rw, H = Math.Max(oh, rh);
            var tex = new MemoryStream();
            var empty = new byte[16];
            int level0 = 0;
            for (int k = 0; k < nlev; k++)
            {
                int obw = Blocks(Math.Max(1, ow >> k)), obh = Blocks(Math.Max(1, oh >> k));
                int jbw = Blocks(Math.Max(1, rw >> k)), jbh = Blocks(Math.Max(1, rh >> k));
                int tbh = Blocks(Math.Max(1, H >> k));
                long start = tex.Length;
                for (int by = 0; by < tbh; by++)
                {
                    if (by < obh) tex.Write(olev[k], by * obw * 16, obw * 16); else for (int i = 0; i < obw; i++) tex.Write(empty, 0, 16);
                    if (by < jbh) tex.Write(jlev[k], by * jbw * 16, jbw * 16); else for (int i = 0; i < jbw; i++) tex.Write(empty, 0, 16);
                }
                if (k == 0) level0 = (int)(tex.Length - start);
            }
            byte[] hdr = dds.Take(128).ToArray();
            W32(hdr, 12, H);
            W32(hdr, 16, W);
            W32(hdr, 20, level0);
            if (nlev > 1) { BitConverter.GetBytes(flags | 0x20000).CopyTo(hdr, 8); W32(hdr, 28, nlev); }
            else { BitConverter.GetBytes(flags & ~0x20000u).CopyTo(hdr, 8); W32(hdr, 28, 0); }
            byte[] newDds = hdr.Concat(tex.ToArray()).ToArray();

            // --- 字形の追加
            foreach (var g in jg)
            {
                if (cmap.Contains(g[0])) continue;
                cmap.Add(g[0]);
                map.Add(new[] { g[0], glyphs.Count });
                glyphs.Add(new float[] { ow + g[1], g[2], g[3] });
            }

            // --- .fnt を組み立てる（fnt.Font.build と同じ）
            var o = new MemoryStream();
            o.Write(head, 0, head.Length);
            foreach (var g in glyphs) foreach (var v in g) o.Write(BitConverter.GetBytes(v), 0, 4);
            int mapOff = (int)o.Length;
            foreach (var cg in map.OrderBy(x => x[0]))  // 安定ソート（Python の sorted と同じ）
            {
                o.Write(BitConverter.GetBytes((ushort)cg[0]), 0, 2);
                o.Write(BitConverter.GetBytes((ushort)cg[1]), 0, 2);
            }
            o.Write(new byte[] { 0xff, 0xff, 0xff, 0xff }, 0, 4);
            int mapEnd = (int)o.Length;
            int nmNew = (mapEnd - mapOff) / 4;
            o.Write(new byte[8], 0, 8);
            int pad = (int)((0x80 - o.Length % 0x80) % 0x80);
            o.Write(new byte[pad], 0, pad);
            int newDescOff = (int)o.Length;
            byte[] nd = (byte[])desc.Clone();
            int dh = I32(newDds, 12), dw = I32(newDds, 16);
            int mips = Math.Max(1, I32(newDds, 28));
            W32(nd, 0, dw);
            W32(nd, 4, dh);
            W32(nd, 0x40, mips);
            W32(nd, 0x44, newDds.Length);
            o.Write(nd, 0, nd.Length);
            int newDdsOff = (int)o.Length;
            o.Write(newDds, 0, newDds.Length);
            int newReloc = (int)o.Length;
            int shift = newDescOff - descOff;
            o.Write(BitConverter.GetBytes(targets.Count), 0, 4);
            for (int i = 0; i < targets.Count; i++)
            {
                int t = targets[i] >= descOff ? targets[i] + shift : targets[i];
                o.Write(BitConverter.GetBytes(t - (newReloc + 4 + 4 * i)), 0, 4);
            }
            byte[] outp = o.ToArray();
            W32(outp, 0x00, newReloc);
            W32(outp, 0x08, newDdsOff - 0x08);
            W32(outp, 0x18, mapEnd - 8);
            W32(outp, 0x1c, glyphs.Count);
            W32(outp, 0x20, nmNew);
            W32(outp, 0x44, 0x60 - 0x44);
            W32(outp, 0x48, mapOff - 0x48);
            if (outp.Length > MAX_FNT_SIZE) throw new Exception("フォントが大きすぎます");
            return outp;
        }
    }

    // ------------------------------------------------------------------ LEGOIndy.exe
    static class ExePatch
    {
        const uint IMAGE_BASE = 0x400000;
        static readonly int[] TABLES = { 0x521d10, 0x521e48 };  // {u32 id, u32 文字列 VA} × 38（ファイル位置）
        const int NSTR = 38;
        const int BUTTON_TABLE = 0x51cd70;  // 英語のボタン名 {u32 文字列 VA} × 56
        const int NBTN = 56;
        // フォントのテクスチャを作るときの DDS サイズの上限 0x200000（2MB）→ 16MB
        const int DDS_LIMIT_OFF = 0x303b3a;
        static readonly byte[] DDS_LIMIT_OLD = { 0xc7, 0x40, 0x78, 0x00, 0x00, 0x20, 0x00 };
        static readonly byte[] DDS_LIMIT_NEW = { 0xc7, 0x40, 0x78, 0x00, 0x00, 0x00, 0x01 };
        // キャラクター名を strcpy するスタック上の小さな領域を、新セクション内の固定領域に付け替える
        const int NAME_BUF = 256, NNAME_BUF = 3;
        class NamePatch { public int Buf, Off; public byte[] Old; public Func<uint, byte[]> Make; }
        static byte[] U32(uint v) { return BitConverter.GetBytes(v); }
        static readonly NamePatch[] NAME_PATCHES =
        {
            new NamePatch { Buf = 0, Off = 0x24c6f5, Old = new byte[] { 0x6a, 0x00, 0x8d, 0x44, 0x24, 0x54, 0x50, 0x6a, 0x00 },
                            Make = b => new byte[] { 0x6a, 0x00, 0x68 }.Concat(U32(b)).Concat(new byte[] { 0x6a, 0x00 }).ToArray() },
            new NamePatch { Buf = 0, Off = 0x24c742, Old = new byte[] { 0x8d, 0x84, 0x24, 0x8c, 0x00, 0x00, 0x00 },
                            Make = b => new byte[] { 0xb8 }.Concat(U32(b)).Concat(new byte[] { 0x90, 0x90 }).ToArray() },
            new NamePatch { Buf = 1, Off = 0x09933f, Old = new byte[] { 0x8d, 0x84, 0x24, 0x98, 0x00, 0x00, 0x00 },
                            Make = b => new byte[] { 0xb8 }.Concat(U32(b)).Concat(new byte[] { 0x90, 0x90 }).ToArray() },
            new NamePatch { Buf = 2, Off = 0x0dfbc9, Old = new byte[] { 0x8d, 0x94, 0x24, 0x78, 0x01, 0x00, 0x00 },
                            Make = b => new byte[] { 0xba }.Concat(U32(b)).Concat(new byte[] { 0x90, 0x90 }).ToArray() },
        };

        static string Sha1(byte[] d)
        {
            using (var sha = SHA1.Create()) return BitConverter.ToString(sha.ComputeHash(d)).Replace("-", "").ToLowerInvariant();
        }

        /// 元の exe（退避済みならその控え）を読み、対応している版か確かめる
        public static byte[] ReadOriginal(string game)
        {
            string exe = Path.Combine(game, GAME_EXE), bak = Path.Combine(game, EXE_BAK);
            byte[] d = File.ReadAllBytes(File.Exists(bak) ? bak : exe);
            if (!EXE_SHA1.Contains(Sha1(d)))
                throw new Exception(File.Exists(bak)
                    ? EXE_BAK + " が想定と違います。"
                    : "対応していない " + GAME_EXE + " です（Amazon Games 版のみ対応）。何も変更していません。");
            return d;
        }

        public static bool Uninstall(string game)
        {
            string exe = Path.Combine(game, GAME_EXE), bak = Path.Combine(game, EXE_BAK);
            if (!File.Exists(bak)) return false;
            File.Copy(bak, exe, true);
            File.Delete(bak);
            return true;
        }

        public static void Install(string game, byte[] orig, SortedDictionary<int, string> tr, Dictionary<string, TrItem> buttons)
        {
            string exe = Path.Combine(game, GAME_EXE), bak = Path.Combine(game, EXE_BAK);
            byte[] patched = Patch(orig, tr, buttons);
            if (!File.Exists(bak)) File.Copy(exe, bak, false);
            File.WriteAllBytes(exe, patched);
        }

        class Sec { public uint VS, VA, RS, RA; }

        static List<Sec> Sections(byte[] d)
        {
            int pe = I32(d, 0x3c);
            int n = BitConverter.ToUInt16(d, pe + 6);
            int so = pe + 24 + BitConverter.ToUInt16(d, pe + 20);
            var o = new List<Sec>();
            for (int i = 0; i < n; i++)
            {
                int h = so + 40 * i;
                o.Add(new Sec { VS = BitConverter.ToUInt32(d, h + 8), VA = BitConverter.ToUInt32(d, h + 12), RS = BitConverter.ToUInt32(d, h + 16), RA = BitConverter.ToUInt32(d, h + 20) });
            }
            return o;
        }

        static int I32(byte[] d, int p) { return BitConverter.ToInt32(d, p); }

        static int V2F(List<Sec> secs, uint v)
        {
            v -= IMAGE_BASE;
            foreach (var s in secs) if (s.VA <= v && v < s.VA + s.RS) return (int)(s.RA + v - s.VA);
            throw new Exception("exe の構造が想定外です");
        }

        static string CStr(byte[] d, int o)
        {
            int e = o; while (d[e] != 0) e++;
            return Encoding.UTF8.GetString(d, o, e - o);
        }

        static byte[] Patch(byte[] orig, SortedDictionary<int, string> tr, Dictionary<string, TrItem> buttons)
        {
            var d = new List<byte>(orig);
            var secs = Sections(orig);
            // ボタン名の表（番号 → 英語名）。訳は英語名ごとにまとめる（exe_patch.py と同じ並び）
            var btnEn = new string[NBTN];
            for (int i = 0; i < NBTN; i++) btnEn[i] = CStr(orig, V2F(secs, BitConverter.ToUInt32(orig, BUTTON_TABLE + 4 * i)));
            var btnTr = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in buttons)
            {
                int i = int.Parse(kv.Key);
                if (kv.Value.Src != SrcHash(btnEn[i])) throw new Exception("ボタン名の表が想定と違います");
                btnTr[btnEn[i]] = kv.Value.Ja;
            }
            // 訳文を 1 つの塊にまとめる
            var blob = new List<byte>();
            var idOff = new Dictionary<int, int>();
            var btnOff = new Dictionary<string, int>();
            Action<string> add = s =>
            {
                blob.AddRange(Encoding.UTF8.GetBytes(s));
                blob.Add(0);
                while (blob.Count % 4 != 0) blob.Add(0);
            };
            foreach (var kv in tr) { idOff[kv.Key] = blob.Count; add(kv.Value); }
            foreach (var kv in btnTr) { btnOff[kv.Key] = blob.Count; add(kv.Value); }

            if (!Same(orig, DDS_LIMIT_OFF, DDS_LIMIT_OLD)) throw new Exception("exe の構造が想定外です（DDS）");
            Put(d, DDS_LIMIT_OFF, DDS_LIMIT_NEW);
            foreach (var np in NAME_PATCHES) if (!Same(orig, np.Off, np.Old)) throw new Exception("exe の構造が想定外です（名前）");
            int bufsAt = blob.Count;
            uint baseVa = AddSection(d, blob.ToArray(), NAME_BUF * NNAME_BUF);
            foreach (var np in NAME_PATCHES)
            {
                var nb = np.Make((uint)(baseVa + bufsAt + NAME_BUF * np.Buf));
                if (nb.Length != np.Old.Length) throw new Exception("内部エラー");
                Put(d, np.Off, nb);
            }
            foreach (var t in TABLES)
                for (int i = 0; i < NSTR; i++)
                {
                    int sid = I32(orig, t + 8 * i);
                    if (idOff.ContainsKey(sid)) Put(d, t + 8 * i + 4, U32((uint)(baseVa + idOff[sid])));
                }
            for (int i = 0; i < NBTN; i++)
                if (btnOff.ContainsKey(btnEn[i])) Put(d, BUTTON_TABLE + 4 * i, U32((uint)(baseVa + btnOff[btnEn[i]])));
            return d.ToArray();
        }

        static bool Same(byte[] d, int off, byte[] b)
        {
            for (int i = 0; i < b.Length; i++) if (d[off + i] != b[i]) return false;
            return true;
        }

        static void Put(List<byte> d, int off, byte[] b) { for (int i = 0; i < b.Length; i++) d[off + i] = b[i]; }
        static uint GetU32(List<byte> d, int off) { return (uint)(d[off] | d[off + 1] << 8 | d[off + 2] << 16 | d[off + 3] << 24); }

        /// 末尾の署名を外し、読み書きできるセクション .jptext（data + bss バイトの 0）を足す。VA を返す
        static uint AddSection(List<byte> d, byte[] data, int bss)
        {
            int pe = (int)GetU32(d, 0x3c);
            int oh = pe + 24;
            int ns = d[pe + 6] | d[pe + 7] << 8;
            int so = oh + (d[pe + 20] | d[pe + 21] << 8);
            uint salign = GetU32(d, oh + 32), falign = GetU32(d, oh + 36);
            if (so + 40 * (ns + 1) > 0x1000) throw new Exception("exe のセクション表に空きがありません");
            for (int i = so + 40 * ns; i < so + 40 * (ns + 1); i++) if (d[i] != 0) throw new Exception("exe のセクション表に空きがありません");
            uint certOff = GetU32(d, oh + 96 + 32), certSize = GetU32(d, oh + 96 + 36);
            if (certOff != 0 && certOff + certSize == d.Count)
            {
                d.RemoveRange((int)certOff, d.Count - (int)certOff);
                Put(d, oh + 96 + 32, U32(0));
                Put(d, oh + 96 + 36, U32(0));
            }
            uint raw = (uint)((d.Count + falign - 1) & ~(falign - 1));
            while (d.Count < raw) d.Add(0);
            var all = data.Concat(new byte[bss]).ToArray();
            uint size = (uint)((all.Length + falign - 1) & ~(falign - 1));
            d.AddRange(all);
            d.AddRange(new byte[size - all.Length]);
            uint va = GetU32(d, oh + 56);
            int h = so + 40 * ns;
            Put(d, h, Encoding.ASCII.GetBytes(".jptext\0"));
            Put(d, h + 8, U32((uint)all.Length));
            Put(d, h + 12, U32(va));
            Put(d, h + 16, U32(size));
            Put(d, h + 20, U32(raw));
            Put(d, h + 24, new byte[12]);
            Put(d, h + 36, U32(0xC0000040));  // 初期化済みデータ・読み書き可
            d[pe + 6] = (byte)(ns + 1); d[pe + 7] = (byte)((ns + 1) >> 8);
            Put(d, oh + 56, U32((va + size + salign - 1) & ~(salign - 1)));
            Put(d, oh + 64, U32(0));  // CheckSum
            return IMAGE_BASE + va;
        }
    }
}
