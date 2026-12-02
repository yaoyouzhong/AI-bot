"""Select product CI by changed paths; documentation/tooling never rebuild apps."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import time

from component_versions import SEMVER


def classify(paths, desktop_platform="all"):
    result = {key: False for key in ("windows", "macos", "firmware", "tools", "docs")}
    for path in paths:
        path = path.replace('\\', '/')
        result["tools"] = True
        if path.startswith("windows-app/"):
            result["windows"] = True
        elif path.startswith("mac-app/"):
            result["macos"] = True
        elif path.startswith(("esp8266/", "firmware/")):
            result["docs" if path.endswith(".md") else "firmware"] = True
        elif path == "VERSION":
            result["windows"] |= desktop_platform in ("windows", "all")
            result["macos"] |= desktop_platform in ("macos", "all")
        elif path.startswith(("scripts/", "tools/", ".github/", "licenses/")) or path in ("release-manifest.json", "download-catalog.json", "gallery-hd-downloads.json"):
            pass
        elif path.startswith("docs/") or Path(path).suffix.lower() in (".md", ".png", ".jpg", ".jpeg", ".svg") or path in ("LICENSE", "THIRD_PARTY_NOTICES.md", "versions/TAB5", ".gitignore", ".gitattributes"):
            result["docs"] = True
        else:
            result["windows"] = result["macos"] = result["firmware"] = True
    return result


def release_changes(paths, read, base, head):
    """Only exempt the unshipped platform's exact mirror of the root version."""
    if "VERSION" not in paths:
        return classify(paths)
    mirrors = {
        "windows": ("mac-app/Info.plist", rb"(<key>CFBundleShortVersionString</key>\s*<string>)", rb"(</string>)"),
        "macos": ("windows-app/AIBotBridge/AIBotBridge.csproj", rb"(<Version>)", rb"(</Version>)"),
    }
    try:
        manifest = json.loads(read(head, "release-manifest.json"))
        platform = manifest["components"]["bridge"]["desktopPlatform"]
        if platform not in mirrors:
            return classify(paths)
        path, start, end = mirrors[platform]
        if path not in paths:
            return classify(paths)
        old = read(base, "VERSION").decode("ascii").strip()
        new = read(head, "VERSION").decode("ascii").strip()
        if old == new or not (SEMVER.fullmatch(old) and SEMVER.fullmatch(new)):
            return classify(paths)
        updated, count = re.subn(start + re.escape(old.encode()) + end,
                                 lambda m: m[1] + new.encode() + m[2], read(base, path))
        if count == 1 and updated == read(head, path):
            return classify(paths - {path}, platform)
    except (ValueError, KeyError, TypeError, subprocess.CalledProcessError):
        pass  # Missing or unreadable release metadata keeps normal platform checks.
    return classify(paths)


def changed(base, head):
    if not base or set(base) == {"0"}:
        return {key: True for key in ("windows", "macos", "firmware", "tools", "docs")}
    try:
        paths = subprocess.check_output(["git", "diff", "--no-renames", "--name-only", "-z", base, head], text=True).split('\0')
    except subprocess.CalledProcessError:
        return {key: True for key in ("windows", "macos", "firmware", "tools", "docs")}
    def read(ref, path):
        return subprocess.check_output(["git", "show", f"{ref}:{path}"], stderr=subprocess.DEVNULL)
    return release_changes(set(filter(None, paths)), read, base, head)


def actions_api(path):
    return json.loads(subprocess.check_output(["gh", "api", path], timeout=45))


def verified_pr_run(repo, number, head, merge):
    """Reuse only code CI for this PR's exact synthetic merge commit."""
    endpoint = f"repos/{repo}/actions"
    runs = actions_api(f"{endpoint}/workflows/ci.yml/runs?event=pull_request&head_sha={head}&per_page=100")
    title = f"PR {number} {merge} code"
    matches = [r for r in runs["workflow_runs"] if r["display_title"] == title and r["head_sha"] == head]
    if not matches:
        return False  # Includes PRs opened before the workflow recorded this identity.
    run = max(matches, key=lambda item: item["id"])
    run_path = f"{endpoint}/runs/{run['id']}"
    deadline = time.monotonic() + 30 * 60
    while run["status"] != "completed":
        if time.monotonic() >= deadline:
            raise ValueError(f"Code CI {run['id']} is still pending")
        time.sleep(15)
        run = actions_api(run_path)
    if run["conclusion"] != "success":
        raise ValueError(f"Code CI {run['id']} finished with {run['conclusion']}")
    jobs = actions_api(f"{run_path}/attempts/{run['run_attempt']}/jobs?per_page=100")["jobs"]
    if not any(j["name"] == "alignment-check" and j["conclusion"] == "success" for j in jobs):
        raise ValueError(f"Code CI {run['id']} has no successful required check")
    print(f"Verified code CI {run['id']} for PR {number}, merge {merge}")
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True)
    parser.add_argument("--head", default="HEAD")
    args = parser.parse_args()
    number = os.environ.get("METADATA_PR")
    if number and verified_pr_run(os.environ["GITHUB_REPOSITORY"], number, args.head, os.environ["GITHUB_SHA"]):
        result = classify([])
    else:
        result = changed(args.base, args.head)
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            for key, value in result.items():
                output.write(f"{key}={str(value).lower()}\n")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
