"""Validate a reviewed text-only catalogue delta and refresh derived coverage."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import subprocess

from apply_full_art_editorial import GUIDES, ROOT, refresh_coverage, encode
from package_daily_art import select_guides


def old_json(ref, name):
    return json.loads(subprocess.check_output(
        ["git", "show", f"{ref}:docs/art-guides/{name}"], cwd=ROOT))


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def validate(base):
    before = old_json(base, "catalog.zh.json")
    path = GUIDES / "catalog.zh.json"
    after = json.loads(path.read_bytes())
    annual = json.loads((GUIDES / "annual-materials-2026-10-12.zh.json").read_bytes())
    previous = before["works"]
    current = after["works"]
    assert [(w["id"], w["workId"], w["category"]) for w in previous] == [(w["id"], w["workId"], w["category"]) for w in current]
    assert annual == old_json(base, "annual-materials-2026-10-12.zh.json")
    changed = [(a, b) for a, b in zip(previous, current) if a != b]
    annual_ids = {w["id"] for w in annual["works"]}
    research = json.loads((GUIDES / "research-status.zh.json").read_bytes())["works"]
    reviews = json.loads((GUIDES / "reviewed-transcriptions.zh.json").read_bytes())["works"]
    old_reviews = old_json(base, "reviewed-transcriptions.zh.json")["works"]
    assert old_reviews.keys() <= reviews.keys()
    assert all(reviews[k] == v for k, v in old_reviews.items())
    counts = Counter()
    snapshots = {}
    def strings(value):
        if isinstance(value, str):
            yield value
        elif isinstance(value, dict):
            for item in value.values():
                yield from strings(item)
        elif isinstance(value, list):
            for item in value:
                yield from strings(item)
    for old, new in changed:
        key = new["id"]
        assert new["category"] == "calligraphy" and key not in annual_ids
        assert set(k for k in old.keys() | new.keys() if old.get(k) != new.get(k)) <= {"transcription", "sources", "research", "overview"}
        original, reading = old["transcription"], new["transcription"]
        assert original["status"] == "not_available"
        assert reading["status"] in ("source_verified", "reference_verified")
        assert research[key]["original"]["status"] == reading["status"]
        assert all(s in new["sources"] for s in old["sources"])
        ids = [s["id"] for s in new["sources"]]
        assert len(ids) == len(set(ids)) and reading["sourceId"] in ids
        for source in new["sources"]:
            if source in old["sources"]:
                continue
            relative = PurePosixPath(source["snapshot"])
            assert relative.parts[0] == "sources" and len(relative.parts) == 2
            # The snapshot is from the historical evidence archive. Three
            # committed reference texts live in the explicit reference folder.
            locations = [GUIDES / folder / relative.name for folder in ("sources", "reference-texts")]
            found = [p for p in locations if p.is_file() and digest(p) == source["evidenceSha256"]]
            assert len(found) == 1, f"Evidence missing or changed: {key}/{relative.name}"
            assert re.match(r"https?://", source.get("url", source.get("dataUrl", ""))), key
            snapshots[(key, source["id"])] = found[0]
            counts["verifiedNewSourceRecords"] += 1
        evidence = snapshots[(key, reading["sourceId"])]
        text = reading["text"]
        if evidence.suffix == ".txt":
            assert text in evidence.read_text(encoding="utf-8-sig")
            counts["literalText"] += 1
        else:
            data = json.loads(evidence.read_bytes())
            if any(text in value for value in strings(data)):
                counts["literalText"] += 1
            elif key in ("met-671037", "met-671039"):
                assert reading["status"] == "reference_verified" and reading["scope"] == "museum_translation_paraphrase_not_object_transcription"
                assert text == data["chineseContentReference"] + "\n\nEnglish reference (paraphrase): " + data["englishParaphrase"]
                counts["explicitBilingualReference"] += 1
            elif key == "colbase-tnm-TB-1542":
                assert reading["status"] == "source_verified"
                assert text == "天馬出斿囊弓執矢，淵魚共樂微雨夕陰。"
                assert "天馬出斿嚢弓執矢、淵魚共楽微雨夕陰" in data["evidence"]
                assert "嚢、楽" in data["note"] and "囊、樂" in data["note"]
                counts["explicitGlyphNormalization"] += 1
            elif key == "colbase-tnm-TB-1575":
                # Cited public poetry source is checked separately as a
                # literary reference, not an image transcription.
                assert reading["status"] == "reference_verified" and reading["scope"] == "identified_poem_reference_not_object_transcription"
                assert "倪文貞集" in data["note"] and "zh.wikisource.org" in data["evidence"]
                counts["citedLiteraryReference"] += 1
            else:
                raise ValueError(f"Reading does not match committed evidence: {key}")
    for key in reviews.keys() - old_reviews.keys():
        row = next(b for _, b in changed if b["id"] == key)
        assert all(row["transcription"].get(k) == v for k, v in reviews[key].items() if k != "sources")
    assets = json.loads((ROOT / "windows-app/AIBotBridge/Assets/DailyArt/catalog.json").read_bytes())
    assert len(select_guides(after, assets, "2026.12.04.1")["works"]) == len(current)
    report = old_json(base, "coverage.json")
    assert report["verifiedEvidenceRecords"] == sum(len(w["sources"]) for w in previous)
    report["originalTextsRevision"] = after["originalTextsRevision"]
    # Coverage stores the Git LF-normalized catalogue hash, not the
    # workstation checkout hash (Git may materialize CRLF on Windows).
    report["catalogSha256"] = hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest()
    report["verifiedEvidenceRecords"] += counts["verifiedNewSourceRecords"]
    assert report["verifiedEvidenceRecords"] == sum(len(w["sources"]) for w in current)
    scopes = Counter(report["reconciledReadingScopes"])
    scopes.update(b["transcription"]["scope"] for _, b in changed)
    report["reconciledReadingScopes"] = dict(sorted(scopes.items()))
    applied = {w["id"] for w in current if "fullLibraryReview" in w}
    refresh_coverage(report, current, annual["works"], applied)
    report["researchDeltaVerification"] = {
        "baseCommit": base, "changedWorks": len(changed),
        "historicalVerifiedEvidenceRecords": report["verifiedEvidenceRecords"] - counts["verifiedNewSourceRecords"],
        **dict(counts), "annualWorksChanged": 0,
        "historicalEvidenceReverified": False,
    }
    return report


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--base-ref", required=True)
    p.add_argument("--write", action="store_true", help="Update derived coverage.json only")
    a = p.parse_args()
    base = subprocess.check_output(["git", "rev-parse", "--verify", a.base_ref + "^{commit}"], cwd=ROOT, text=True).strip()
    report = validate(base)
    coverage = GUIDES / "coverage.json"
    if a.write:
        coverage.write_text(encode(report), encoding="utf-8", newline="\n")
    else:
        assert json.loads(coverage.read_bytes()) == report, "Derived coverage is stale"
    print(json.dumps({"transcriptions":report["transcriptions"],"union":report["libraryIncludingAnnualOnly"],"delta":report["researchDeltaVerification"]},ensure_ascii=False))
