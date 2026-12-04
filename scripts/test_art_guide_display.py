"""Run the actual desktop display composers against the committed guide library."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[1]
GUIDES = ROOT / "docs/art-guides"
FALLBACK = "此图库尚未提供作品简介。"


def expected(brief, overview, separator):
    b, o = (brief or "").strip(), (overview or "").strip()
    if not b:
        return overview if o else FALLBACK
    if not o:
        return brief
    if o == b or (o.startswith(b) and (b[-1] in "。！？.!?" or o[len(b)] in " \t\r\n")):
        return overview
    return brief + separator + overview


def run(dotnet, swiftc):
    paths = [GUIDES / x for x in ("catalog.zh.json", "annual-materials-2026-10-12.zh.json",
                                "supplemental.zh.json", "annual-materials-2026-10-12.html", "preview.html")]
    if not dotnet and not swiftc:
        raise ValueError("At least one desktop composer must be available")
    before = [hashlib.sha256(p.read_bytes()).hexdigest() for p in paths]
    catalog, annual, supplemental = [json.loads(p.read_text(encoding="utf-8-sig"))["works"] for p in paths[:3]]
    ids = {row["id"] for row in catalog}
    assert len(ids) == len(catalog)
    annual_only = [row for row in annual if row["id"] not in ids]
    # The small supplemental file contains metadata overrides, not the annual-only works.
    samples = [dict(brief=row.get("brief"), overview=row.get("overview")) for row in catalog + annual]
    samples += [dict(brief=row.get("brief"), overview=row.get("overview")) for row in supplemental.values()]
    fixture = [
        ("简介。", "简介。"), ("简介。", "简介。独有背景。"), ("简介。", "简介。\n\n年代：明代"),
        ("相近。", "不同的相近。"), ("art", "artifact"), ("相同。", "前文。相同。"),
        (" 简介。 ", "简介。独有后缀。"), (" ", "唯一背景"), ("简介", None), (None, " "),
        ("a b", "ab"), ("摘要", "摘要\n独有后缀"), ("é", "e\u0301"),
    ]
    samples += [dict(brief=b, overview=o) for b, o in fixture]
    known = next(row for row in catalog if row["id"] == "colbase-tnm-TB-1219")
    assert expected(known["brief"], known["overview"], "\n\n") == known["overview"]
    wire = json.dumps(samples, ensure_ascii=False).encode()

    def verify(result, separator):
        actual = json.loads(result)
        assert len(actual) == len(samples)
        for i, (row, value) in enumerate(zip(samples, actual)):
            assert value == expected(row["brief"], row["overview"], separator), f"display mismatch at row {i}"
        return len(actual)

    with tempfile.TemporaryDirectory(prefix="art-guide-display-") as folder:
        d = Path(folder)
        if dotnet:
            project = d / "Probe.csproj"
            source = ROOT / "windows-app/AIBotBridge/ArtGuideDisplay.cs"
            project.write_text(f'''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="{escape(str(source))}" /></ItemGroup></Project>''')
            (d / "Program.cs").write_text('''using System.Text.Json;
    using AIBotBridge;
    using var data=JsonDocument.Parse(Console.OpenStandardInput());
    string? Text(JsonElement r,string k)=>r.GetProperty(k).ValueKind==JsonValueKind.String?r.GetProperty(k).GetString():null;
    var values=data.RootElement.EnumerateArray().Select(r=>ArtGuideDisplay.Introduction(Text(r,"brief"),Text(r,"overview"))).ToArray();
    Console.Write(JsonSerializer.Serialize(values));''')
            subprocess.run([dotnet, "build", str(project), "-c", "Release", "--nologo", "-v", "quiet"], check=True)
            result = subprocess.check_output([dotnet, str(d / "bin/Release/net8.0/Probe.dll")], input=wire)
            print("WINDOWS_COMPOSER_OK", verify(result, os.linesep*2))
        else:
            print("WINDOWS_COMPOSER_SKIPPED dotnet unavailable or excluded")
        if swiftc:
            (d / "main.swift").write_text('''import Foundation
struct Guide: Decodable { let brief: String?; let overview: String? }
let input = FileHandle.standardInput.readDataToEndOfFile()
let rows = try JSONDecoder().decode([Guide].self, from: input)
let answers = rows.map { MacArtGuideDisplay.introduction($0.brief, $0.overview) }
FileHandle.standardOutput.write(try JSONEncoder().encode(answers))
''')
            binary = d / "swift-probe"
            subprocess.run([swiftc, str(ROOT / "mac-app/Sources/AIBotBridge/MacArtGuideDisplay.swift"),
                            str(d / "main.swift"), "-o", str(binary)], check=True)
            print("MAC_COMPOSER_OK", verify(subprocess.check_output([str(binary)], input=wire), "\n\n"))
        else:
            print("MAC_COMPOSER_SKIPPED swiftc unavailable")

    norm = lambda s: re.sub(r"\s+", "", s or "")
    def audit(rows):
        exact = contains = duplicates = repeated = 0
        for row in rows:
            b = norm(row.get("brief"))
            first = norm(re.split(r"\n\s*\n", (row.get("overview") or "").strip(), maxsplit=1)[0])
            exact += bool(b and b == first)
            contains += bool(b and b in first)
            duplicates += bool(b and expected(row.get("brief"), row.get("overview"), "\n\n") == row.get("overview"))
            for key in ("brief", "overview", "looking"):
                parts = [norm(p) for p in re.split(r"\n\s*\n", row.get(key) or "") if norm(p)]
                repeated += len(parts) != len(set(parts))
        return dict(works=len(rows), exactFirstParagraph=exact, containsBrief=contains,
                    displayDedup=duplicates, repeatedFieldCount=repeated)
    # Static readers render overview alone; generated intro and detail are separate views.
    assert "esc(w.overview)" in paths[3].read_text(encoding="utf-8-sig") and "esc(w.brief)" not in paths[3].read_text(encoding="utf-8-sig")
    assert "escapeHTML(work.overview)" in paths[4].read_text(encoding="utf-8-sig") and "escapeHTML(work.brief)" not in paths[4].read_text(encoding="utf-8-sig")
    assert before == [hashlib.sha256(p.read_bytes()).hexdigest() for p in paths]
    print("ART_GUIDE_DISPLAY_OK", json.dumps(dict(catalog=audit(catalog), annual=audit(annual),
        annualOnly=audit(annual_only), union=audit(catalog + annual_only), supplementalOverrides=len(supplemental),
        fixtures=len(fixture), sourcesUnchanged=True), ensure_ascii=False))


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dotnet", default=shutil.which("dotnet"))
    p.add_argument("--swiftc", default=shutil.which("swiftc"))
    p.add_argument("--skip-dotnet", action="store_true")
    p.add_argument("--skip-swiftc", action="store_true")
    args = p.parse_args()
    run(None if args.skip_dotnet else args.dotnet, None if args.skip_swiftc else args.swiftc)
