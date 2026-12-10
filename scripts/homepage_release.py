"""Generate only the managed bilingual latest-release block from public metadata.

The published notes are the source of the summary, not the release target in
VERSION. The catalog determines the actual published per-platform versions.
Media, historic prose, and install documentation are deliberately not edited.
"""
import argparse
import json
from pathlib import Path
import re

from product_release import valid_product_tag
from github_cli import run_cli

START = "<!-- latest-product:start -->"
END = "<!-- latest-product:end -->"
HEADINGS = {"README.md": "## 最新更新", "README.en.md": "## Recent updates"}
LABELS = {
    "README.md": ("Windows", "Mac", "TAB5", "ESP8266"),
    "README.en.md": ("Windows", "Mac", "TAB5", "ESP8266"),
}
KEYS = ("windows", "macos", "tab5-upgrade", "esp8266")
CATEGORIES = (
    ("新增", "优化", "修复", "其他"),
    ("Added", "Improvements", "Fixes", "Other"),
)


def latest_tag(catalog):
    tags = {v["tag"] for k, v in catalog["downloads"].items() if k in KEYS and valid_product_tag(v["tag"])}
    if not tags:
        raise ValueError("No published product tag in the download catalog")
    return max(tags, key=lambda tag: tuple(map(int, tag[1:].split("."))))


def note_examples(body, language):
    """Take the first actual bullet per release-note group/category.

    Accept the current grouped product template and older generated notes.
    Keep wording in full; never infer a category from natural language.
    """
    clean = re.sub(r"<!--.*?-->", "", body.replace("\r\n", "\n"), flags=re.S)
    parts = clean.split("\n## English\n")
    if len(parts) != 2:
        raise ValueError("Public product notes must contain Chinese and English")
    text = parts[language]
    if language == 0:
        # Exclude the downloads table and introductory download bullets.
        start = re.search(r"(?m)^## (?!下载\s*$).+", text)
        if start is None:
            raise ValueError("Missing Chinese product change notes")
        text = text[start.start():]
    group, category = "", ""
    selected = {}
    for line in text.splitlines():
        if heading := re.fullmatch(r"#{2,5} (.+)", line):
            label = heading[1].strip()
            if label in CATEGORIES[language]:
                category = label
            else:
                group, category = label, ""
        elif heading := re.fullmatch(r"\*\*(.+)\*\*", line):
            if heading[1] in CATEGORIES[language]:
                category = heading[1]
        elif bullet := re.fullmatch(r"(?:[-*]|[0-9]+\.) (.+)", line):
            # Component versions/unchanged scope are supplied by the authoritative catalog.
            if ("沿用" in group or "unchanged" in group.lower()
                    or group in ("下载", "Downloads")):
                continue
            selected.setdefault((group, category), bullet[1])
    if not selected:
        raise ValueError("Published notes contain no extractable update bullets")
    return selected


def version_line(catalog, readme):
    versions = " · ".join(f"{label} {catalog['downloads'][key]['version']}"
                          for label, key in zip(LABELS[readme], KEYS))
    return ("当前公开版本：" if readme == "README.md" else "Current public versions: ") + versions


def check_catalog(root, catalog, repository="yaoyouzhong/AI-bot"):
    """Offline guard used by the ordinary download-catalog CI check.

    Allow the already-reviewed v1.0.55 migration prose only. All subsequent
    product closeouts must retain the exact managed version/link block.
    """
    tag = latest_tag(catalog)
    link = f"https://github.com/{repository}/releases/tag/{tag}"
    texts = {name: (root/name).read_text(encoding="utf-8") for name in HEADINGS}
    if tag == "v1.0.55" and all(START not in text and END not in text for text in texts.values()):
        for name, heading in HEADINGS.items():
            _, sep, rest = texts[name].partition(heading + "\n\n")
            paragraph = rest.split("\n\n", 1)[0]
            if not sep or link + ")" not in paragraph or any(
                data["version"] not in paragraph for data in catalog["downloads"].values() if data["tag"] == tag
            ):
                raise ValueError("Stale homepage legacy migration summary: " + name)
        return
    for name, heading in HEADINGS.items():
        text = texts[name]
        if text.count(START) != 1 or text.count(END) != 1 or heading + "\n\n" + START not in text:
            raise ValueError("Missing managed latest-product block: " + name)
        block = text.split(START, 1)[1].split(END, 1)[0]
        if f"**{tag}**" not in block.splitlines() and f"**{tag}** · " not in block:
            raise ValueError("Stale homepage product tag: " + name)
        if link + ")" not in block or version_line(catalog, name) not in block.splitlines():
            raise ValueError("Stale homepage product link or component versions: " + name)


def render(catalog, tag, body, readme, repository):
    if tag != latest_tag(catalog):
        raise ValueError("Refusing to label an older product release as the latest")
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository):
        raise ValueError("Invalid repository")
    language = int(readme == "README.en.md")
    release_link = f"https://github.com/{repository}/releases/tag/{tag}"
    link_label = ("完整更新说明", "Full release notes")[language]
    lines = [
        START,
        "",
        f"**{tag}** · [{link_label}]({release_link})",
        "",
        version_line(catalog, readme),
        "",
    ]
    for (group, category), bullet in note_examples(body, language).items():
        context = " · ".join(x for x in (group, category) if x and x != "本次更新")
        lines.append(f"- **{context}**：{bullet}" if context and language == 0
                     else f"- **{context}:** {bullet}" if context else f"- {bullet}")
    return "\n".join([*lines, "", END])


def replace_block(text, heading, block):
    if len(re.findall(rf"(?m)^{re.escape(heading)}$", text)) != 1:
        raise ValueError("Expected exactly one homepage recent-update heading")
    if text.count(START) == text.count(END) == 0:
        return text.replace(heading + "\n", heading + "\n\n" + block + "\n", 1)
    if text.count(START) != 1 or text.count(END) != 1:
        raise ValueError("Missing or duplicate managed latest-product markers")
    expected_location = heading + "\n\n" + START
    if expected_location not in text or text.index(END) < text.index(START):
        raise ValueError("Latest-product block must immediately follow recent-update heading")
    return re.sub(re.escape(START) + r".*?" + re.escape(END), lambda _: block, text, flags=re.S)


def update(root, repository, tag, body, *, check=False):
    catalog = json.loads((root / "download-catalog.json").read_text(encoding="utf-8"))
    outputs = {}
    for name, heading in HEADINGS.items():
        path = root / name
        text = path.read_text(encoding="utf-8")
        outputs[path] = replace_block(text, heading, render(catalog, tag, body, name, repository))
    for path, result in outputs.items():
        if check:
            if path.read_text(encoding="utf-8") != result:
                raise ValueError("Stale homepage latest product summary: " + path.name)
        else:
            path.write_text(result, encoding="utf-8", newline="\n")


def public_body(repository, tag):
    release = json.loads(run_cli(["release", "view", tag, "--repo", repository, "--json",
                                  "tagName,isDraft,isPrerelease,body"], timeout=60).stdout)
    if (release["tagName"] != tag or release["isDraft"] is not False or release["isPrerelease"] is not False
            or not valid_product_tag(tag)):
        raise ValueError("A verified public product release is required")
    return release["body"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("sync", "check"))
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--repo", default="yaoyouzhong/AI-bot")
    parser.add_argument("--tag", required=True)
    args = parser.parse_args()
    update(args.root, args.repo, args.tag, public_body(args.repo, args.tag), check=args.command == "check")
    print("HOMEPAGE_LATEST_PRODUCT_OK", args.tag)


if __name__ == "__main__":
    main()
