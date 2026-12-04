"""Byte-preserving repackage regression with small synthetic image members."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import zipfile
from types import SimpleNamespace

from repackage_art_guide_delta import ROOT, main, hash_file, require
from package_daily_art import encode, select_guides


def run(base):
    old = json.loads(subprocess.check_output(["git","show",base+":docs/art-guides/catalog.zh.json"],cwd=ROOT))
    new_path = ROOT/"docs/art-guides/catalog.zh.json"
    new=json.loads(new_path.read_bytes())
    old_by_id={w["id"]:w for w in old["works"]}
    changed=[w["id"] for w in new["works"] if w!=old_by_id[w["id"]]]
    unchanged=next(w["id"] for w in old["works"] if w["category"]=="calligraphy" and w["id"] not in changed)
    ids=set(changed+[unchanged])
    works=[dict(w,frames=[f"p{i}.jpg"],portraitFrames=[f"v{i}.jpg"])
           for i,w in enumerate(json.loads((ROOT/"windows-app/AIBotBridge/Assets/DailyArt/catalog.json").read_bytes()))
           if w["id"] in ids]
    assert len(works)==len(ids)
    version="2026.12.04.1";old_version="2026.11.12.1"
    with tempfile.TemporaryDirectory(prefix="art-delta-test-") as d:
        root=Path(d);std=root/"old-standard";std.mkdir();hd=root/"old-hd";hd.mkdir()
        guides=select_guides(old,works,old_version)
        files={"catalog.json":encode(works),"guides.zh.json":encode(guides),
               "annual-index.json":encode({"schema":1,"category":"calligraphy","ids":[unchanged]}),
               "README.md":b"Standard 2026.11.12.1"}
        for w in works:
            for f in w["frames"]+w["portraitFrames"]:
                files[f]=("synthetic image "+f).encode()
        hashes={n:hashlib.sha256(b).hexdigest() for n,b in files.items()}
        manifest={"schemaVersion":2,"version":old_version,"category":"calligraphy","collection":"full",
                  "works":len(works),"frames":len(works)*2,"files":hashes}
        files["PACK.json"]=encode(manifest)
        for n,b in files.items():(std/n).write_bytes(b)
        with zipfile.ZipFile(hd/"standard.zip","w") as z:
            for n,b in files.items():z.writestr(n,b)
        source=b"synthetic HD material"
        (hd/"source.jpg").write_bytes(source)
        srcsha=hashlib.sha256(source).hexdigest()
        (hd/"catalog.json").write_bytes(encode({"schema":1,"category":"calligraphy","edition":old_version+"-full",
            "works":[{"id":w["id"],"workId":w["workId"]} for w in works]}))
        (hd/"desktop-index.relative.json").write_bytes(encode({"schema":1,"sources":{"a":{"path":"source.jpg","sha256":srcsha,"width":10,"height":10}},
            "pages":[{"category":"calligraphy","id":w["id"],"workId":w["workId"],"frame":w["frames"][0],"previewSha256":hashes[w["frames"][0]],
                      "width":10,"height":10,"parts":[{"source":"a","crop":[0,0,10,10],"dest":[0,0,10,10],"rotation":0}]} for w in works]}))
        (hd/"README.md").write_text("HD "+old_version)
        contents={p.name:hash_file(p) for p in hd.iterdir()}
        (hd/"SHA256SUMS.txt").write_text("".join(f"{h}  {n}\n" for n,h in contents.items()))
        # Generated local absolute-path index must never enter the archive.
        (hd/"desktop-originals.json").write_text('{"localOnly":true}')
        a=SimpleNamespace(old_standard=std,old_hd=hd,catalog=new_path,base_ref=base,category="calligraphy",
            old_version=old_version,version=version,expected_changes=len(changed),expected_works=len(works),expected_frames=len(works)*2,
            output=root/"new",new_standard=None,new_standard_sha=None,new_hd=None,new_hd_sha=None)
        main(a)
        standard_zip=next(a.output.glob("*standard*.zip"));hd_zip=next(a.output.glob("*hd*.zip"))
        with zipfile.ZipFile(standard_zip) as z:
            updated=json.loads(z.read("guides.zh.json"))
            assert sum(x!=y for x,y in zip(guides["works"],updated["works"]))==len(changed)
            assert all(z.read(n)==b for n,b in files.items() if n not in ("PACK.json","guides.zh.json","README.md"))
        with zipfile.ZipFile(hd_zip) as z:
            prefix=z.namelist()[0].split("/")[0]+"/"
            assert z.read(prefix+"source.jpg")==source
            assert z.read(prefix+"desktop-index.relative.json")== (hd/"desktop-index.relative.json").read_bytes()
            assert z.read(prefix+"standard.zip")==standard_zip.read_bytes()
            assert prefix+"desktop-originals.json" not in z.namelist()
        a.output=root/"existing"
        a.new_standard=standard_zip;a.new_standard_sha=hash_file(standard_zip)
        main(a)
        # Match the real production import layout: embedded standard ZIP is
        # removed and the generated local index is present.
        (hd/"standard.zip").unlink()
        (hd/"standard").mkdir()
        a.output=root/"installed"
        a.new_hd=hd_zip;a.new_hd_sha=hash_file(hd_zip)
        main(a)
        # Reject modified source despite unchanged listing.
        (hd/"source.jpg").write_bytes(b"changed")
        a.output=root/"reject"
        try:main(a)
        except ValueError as e:require("checksum mismatch" in str(e),"Unexpected failure")
        else:raise AssertionError("Changed source accepted")
        print("ART_GUIDE_DELTA_REPACKAGE_OK standard+HD, preserve preview/source/index, existing ZIP, reject changed source")


if __name__=="__main__":
    p=argparse.ArgumentParser();p.add_argument("--base-ref",required=True);run(p.parse_args().base_ref)
