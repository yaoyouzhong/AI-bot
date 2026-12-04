"""Validate actual desktop original-text layout against the committed guide library."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import escape
from package_daily_art import select_guides

ROOT = Path(__file__).resolve().parents[1]
GUIDES = ROOT / "docs/art-guides"
FALLBACK = "此作品暂无已核实原文。"


def lf(text):
    return text.replace("\r\n", "\n").replace("\r", "\n")


def run(dotnet, swiftc):
    paths = [GUIDES / name for name in ("catalog.zh.json", "annual-materials-2026-10-12.zh.json")]
    before = [hashlib.sha256(p.read_bytes()).hexdigest() for p in paths]
    catalog, annual = [json.loads(p.read_text(encoding="utf-8-sig"))["works"] for p in paths]
    ids = {r["id"] for r in catalog}
    union = catalog + [r for r in annual if r["id"] not in ids]
    rows = []
    for r in union:
        if r["category"] != "calligraphy":
            continue
        t = r["transcription"]
        reviewed = t["status"] in ("source_verified", "reference_verified")
        rows.append(dict(id=r["id"], title=r["title"], text=(t.get("completeReferenceText") or t["text"]) if reviewed else "",
                         explanation=t.get("explanation", "") if reviewed else ""))
    # Exercise the production pack-guide projection of real representative records,
    # without reading/building any image asset or writing a pack.
    selected_ids = {"npm-K2B000002", "colbase-tnm-TB-1530", "colbase-tnm-TB-667",
                    "met-45660", "calligraphy-met-39919", "cma-2023.162"}
    selected = [r for r in union if r["id"] in selected_ids]
    assert len(selected) == len(selected_ids)
    guides = select_guides(dict(schemaVersion=1, language="zh-CN", works=selected),
        [dict(id=r["id"], workId=r["workId"], category=r["category"], title=r["title"],
              author=r["author"], source=r["sources"][0]["url"], license="fixture",
              frames=["fixture.jpg"]) for r in selected], "2026.12.04")
    for r, packaged in zip(selected, guides["works"]):
        t, p = r["transcription"], packaged["transcription"]
        assert (p.get("completeReferenceText") or p["text"]) == (t.get("completeReferenceText") or t["text"])
        assert p.get("explanation", "") == t.get("explanation", "")
    print("REAL_PACK_GUIDE_PROJECTION_OK", len(selected))
    n = len(rows)
    poem = "橋畔垂楊下碧溪。君家元在北橋西。來時不似人間世。日暖花香山鳥啼。"
    poem_lines = "橋畔垂楊下碧溪。\n君家元在北橋西。\n來時不似人間世。\n日暖花香山鳥啼。"
    couplet = "雪下蓬莱三岛隔，涛翻沧海万鱼飞。"
    # 25 Han + full stop per sentence: four sentences fit a 104-scalar visual block.
    sentence = "山水清幽古木苍松" * 3 + "。"
    prose = sentence * 12
    prose_expected = "\n\n".join([sentence * 4] * 3)
    fixtures = [
        ("书七言绝句", poem, "独立释文，保持标点。\n第二行", poem_lines),
        ("行书七言联", couplet, "", "雪下蓬莱三岛隔，\n涛翻沧海万鱼飞。"),
        ("楷书诗轴", "行到水窮處，坐看雲起時。", "", "行到水窮處，\n坐看雲起時。"),
        ("诗", "题名\r\n\r\n甲乙丙丁戊，\n己庚辛壬癸。\r落款", "", "题名\n\n甲乙丙丁戊，\n己庚辛壬癸。\n落款"),
        ("对联", "永夜閒階臥桂影\n清晨簾幕卷輕霜", "", "永夜閒階臥桂影\n清晨簾幕卷輕霜"),
        ("诗", "甲乙丙丁戊己庚辛壬癸", "", "甲乙丙丁戊己庚辛壬癸"),
        ("诗", "甲乙丙丁戊，己庚辛壬。", "", "甲乙丙丁戊，己庚辛壬。"),
        ("书札", poem, "", poem),
        ("作品", couplet, "", couplet),
        ("绝句", poem + "某某署", "", poem + "某某署"),
        ("序", prose, "原释文。", prose_expected),
        ("书札", prose, "", prose),
        ("序", prose + "（原注）", "", prose + "（原注）"),
        ("序", "文" * 2400, "", "文" * 2400),
        ("序", "", "", ""),
        ("序", "甲。\r乙。", "说明\r\n第二行", "甲。\n乙。"),
        ("联", "𠀀甲乙丙丁，𠀁己庚辛壬。", "", "𠀀甲乙丙丁，\n𠀁己庚辛壬。"),
        ("联", "甲乙丙丁，戊己庚辛", "", "甲乙丙丁，戊己庚辛"),
    ]
    # 8*3+1 =25; four sentences =100; all three visual blocks exact.
    assert len(sentence) == 25
    for i, (title, text, explanation, expected) in enumerate(fixtures):
        rows.append(dict(id=f"fixture-{i}", title=title, text=text, explanation=explanation, expected=expected))
    wire = json.dumps(rows, ensure_ascii=False).encode()

    def verify(result, windows):
        value = json.loads(result)
        assert len(value) == len(rows)
        changed = []
        for i, (row, pair) in enumerate(zip(rows, value)):
            body, chapter = pair
            source = lf(row["text"])
            # Only layout LF insertion or CR/LF normalization is allowed, not even
            # whitespace deletion or changes to punctuation/combining/supplementary scalars.
            assert body.replace("\n", "") == source.replace("\n", ""), row["id"]
            assert "".join(body.split()) == "".join(source.split()), row["id"]
            if "\n" in source:
                assert body == source, row["id"] + " existing lines changed"
            if "expected" in row:
                assert body == row["expected"], (row["id"], body, row["expected"])
            expected_chapter = (body + ("\n\n" + lf(row["explanation"]) if row["explanation"].strip() else "")) if source.strip() else FALLBACK
            assert chapter == (expected_chapter.replace("\n", "\r\n") if windows else expected_chapter), row["id"]
            if i < n and body != source:
                changed.append((row["id"], row["title"], body.count("\n")))
        library = [r for r in rows[:n] if r["text"]]
        print(json.dumps(dict(library=len(library), unavailable=n-len(library),
            sourceWithNewlines=sum("\n" in lf(r["text"]) for r in library),
            singleLine=sum("\n" not in lf(r["text"]) for r in library),
            containsLF=sum("\n" in r["text"] for r in library),
            containsCR=sum("\r" in r["text"] for r in library),
            newlyFormatted=len(changed), formats=changed, fixtures=len(fixtures)), ensure_ascii=False))
        return [pair[0] for pair in value]

    with tempfile.TemporaryDirectory(prefix="art-original-layout-") as folder:
        d = Path(folder)
        results = []
        if dotnet:
            source = ROOT / "windows-app/AIBotBridge/ArtGuideDisplay.cs"
            project = d / "Probe.csproj"
            project.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="{escape(str(source))}" /></ItemGroup></Project>')
            (d / "Program.cs").write_text('''using System.Text.Json;
using AIBotBridge;
using var data=JsonDocument.Parse(Console.OpenStandardInput());
string T(JsonElement r,string k)=>r.GetProperty(k).GetString()!;
var values=data.RootElement.EnumerateArray().Select(r=>new[]{ArtGuideDisplay.OriginalBody(T(r,"title"),T(r,"text")),ArtGuideDisplay.Original(T(r,"title"),T(r,"text"),T(r,"explanation"))}).ToArray();
Console.Write(JsonSerializer.Serialize(values));''')
            subprocess.run([dotnet, "build", str(project), "-c", "Release", "--nologo", "-v", "quiet"], check=True)
            results.append(verify(subprocess.check_output([dotnet, str(d / "bin/Release/net8.0/Probe.dll")], input=wire), True))
            print("WINDOWS_ORIGINAL_LAYOUT_OK", len(rows))
        if swiftc:
            (d / "main.swift").write_text('''import Foundation
struct Guide: Decodable { let title: String; let text: String; let explanation: String }
let rows = try JSONDecoder().decode([Guide].self, from: FileHandle.standardInput.readDataToEndOfFile())
let answers = rows.map { [MacArtGuideDisplay.originalBody($0.title,$0.text),MacArtGuideDisplay.original($0.title,$0.text,$0.explanation)] }
FileHandle.standardOutput.write(try JSONEncoder().encode(answers))
''')
            binary = d / "swift-probe"
            subprocess.run([swiftc, str(ROOT / "mac-app/Sources/AIBotBridge/MacArtGuideDisplay.swift"), str(d / "main.swift"), "-o", str(binary)], check=True)
            results.append(verify(subprocess.check_output([str(binary)], input=wire), False))
            print("MAC_ORIGINAL_LAYOUT_OK", len(rows))
        assert results, "At least one compiler must be available"
        if len(results) == 2:
            assert results[0] == results[1], "Windows and Mac logical layouts differ"
    assert before == [hashlib.sha256(p.read_bytes()).hexdigest() for p in paths]


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dotnet", default=shutil.which("dotnet"))
    p.add_argument("--swiftc", default=shutil.which("swiftc"))
    p.add_argument("--skip-dotnet", action="store_true")
    p.add_argument("--skip-swiftc", action="store_true")
    a = p.parse_args()
    run(None if a.skip_dotnet else a.dotnet, None if a.skip_swiftc else a.swiftc)
