"""DAT からファイルを取り出す: python extract.py <DAT> <出力先> [名前の前方一致...]"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ttdat
dat = ttdat.Dat(sys.argv[1]); out = sys.argv[2]; pre = [p.lower() for p in sys.argv[3:]]
for e in dat.entries:
    if e.name and (not pre or any(e.name.lower().startswith(p) for p in pre)):
        fn = os.path.join(out, e.name)
        os.makedirs(os.path.dirname(fn), exist_ok=True)
        open(fn, 'wb').write(dat.read(e))
