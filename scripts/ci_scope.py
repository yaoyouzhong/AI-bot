"""Select product CI by changed paths; documentation/tooling never rebuild apps."""
import argparse
from datetime import datetime
import json
import os
from pathlib import Path
import re
import subprocess
import time
import sys

from component_versions import SEMVER
from github_cli import run_cli


def classify(paths, desktop_platform="all"):
    result = {key: False for key in ("windows", "macos", "firmware", "tools", "docs")}
    for path in paths:
        path = path.replace('\\', '/')
        result["tools"] = True
        if path == "protocol/fixtures/desktop-wire-v1.json":
            result["windows"] = result["macos"] = True
        elif path.startswith(("windows-app/", "tools/bridge-contracts/")):
            result["windows"] = True
        elif path.startswith("mac-app/"):
            result["macos"] = True
        elif path.startswith(("esp8266/", "firmware/")):
            result["docs" if path.endswith(".md") else "firmware"] = True
        elif path == "VERSION":
            result["windows"] |= desktop_platform in ("windows", "all")
            result["macos"] |= desktop_platform in ("macos", "all")
        elif path.startswith(("scripts/", "tools/", ".github/", "licenses/")) or path in ("release-manifest.json", "download-catalog.json", "gallery-hd-downloads.json", "update-index.json"):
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
    paths = set(filter(None, paths))
    try:
        # The legacy byte-exact mirror exception does not cover changed modes,
        # additions, deletions, or type changes.
        for path in paths & {"mac-app/Info.plist", "windows-app/AIBotBridge/AIBotBridge.csproj"}:
            header = git("diff", "--raw", "--no-renames", base, head, "--", path).split("\t", 1)[0]
            if not re.fullmatch(r":100644 100644 [0-9a-f]+ [0-9a-f]+ M", header):
                return classify(paths)
    except (OSError, ValueError, subprocess.SubprocessError):
        return classify(paths)
    return release_changes(paths, read_blob, base, head)


def actions_api(path):
    return json.loads(run_cli(["api", path], timeout=45).stdout)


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


# Release registration changes only these files. No generic docs/tools glob:
# build inputs, permissions, project files, workflows and release rules must not
# be hidden by a metadata claim.
BRIDGE_MIRRORS = {
    "windows-app/AIBotBridge/AIBotBridge.csproj": rb"(<Version>)%s(</Version>)",
    "mac-app/Info.plist": rb"(<key>CFBundleShortVersionString</key>\s*<string>)%s(</string>)",
}
VERSION_NOTES = {
    "VERSION": ("CHANGELOG.md", "CHANGELOG.zh.md"),
    "versions/TAB5": ("docs/development/TAB5-CHANGELOG.md", "docs/development/TAB5-CHANGELOG.zh.md"),
    "esp8266/VERSION": ("esp8266/CHANGELOG.md", "esp8266/CHANGELOG.zh.md"),
}


def git(*args):
    return subprocess.check_output(["git", *args], stderr=subprocess.DEVNULL).decode("utf-8").strip()


def read_blob(ref, path):
    return subprocess.check_output(["git", "show", f"{ref}:{path}"], stderr=subprocess.DEVNULL)


def registration_only(base, head):
    """Prove a version registration by committed bytes, including modes.

    Notes may only prepend a matching new section; no arbitrary history edits.
    Everything outside this narrow proof goes through ordinary path selection.
    """
    try:
        raw = git("diff", "--no-renames", "--raw", "-z", base, head)
        fields = raw.split("\0")
        if not raw:
            return False
        paths = set()
        for header, path in zip(fields[::2], fields[1::2]):
            if not re.fullmatch(r":100644 100644 [0-9a-f]+ [0-9a-f]+ M", header):
                return False
            paths.add(path)
        if len(fields) != len(paths) * 2 + 1:
            return False
        expected = set()
        for version_path, notes in VERSION_NOTES.items():
            if version_path not in paths:
                continue
            before, after = (read_blob(ref, version_path) for ref in (base, head))
            pattern = rb"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)"
            if version_path == "versions/TAB5":
                pattern += rb"-ui"
            if not all(re.fullmatch(pattern + rb"\n", value) for value in (before, after)):
                return False
            old, new = before[:-1], after[:-1]
            numeric = lambda value: tuple(map(int, value.removesuffix(b"-ui").split(b".")))
            if numeric(new) <= numeric(old):
                return False
            expected.update((version_path, *notes))
            dates = set()
            for path in notes:
                original, updated = (read_blob(ref, path) for ref in (base, head))
                first = re.search(rb"(?m)^## ", original)
                if not first or not re.match(rb"## " + re.escape(old) + rb" - [0-9]{4}-[0-9]{2}-[0-9]{2}\r?$", original[first.start():], re.M):
                    return False
                prefix, suffix = original[:first.start()], original[first.start():]
                if not updated.startswith(prefix) or not updated.endswith(suffix):
                    return False
                inserted = updated[len(prefix):-len(suffix)]
                heading = re.fullmatch(rb"## " + re.escape(new) + rb" - ([0-9]{4}-[0-9]{2}-[0-9]{2})\r?\n[\s\S]+\n", inserted)
                if not heading or len(re.findall(rb"(?m)^## ", inserted)) != 1:
                    return False
                dates.add(datetime.fromisoformat(heading[1].decode("ascii")).date())
            if len(dates) != 1:
                return False
            if version_path == "VERSION":
                for path, pattern in BRIDGE_MIRRORS.items():
                    original, updated = (read_blob(ref, path) for ref in (base, head))
                    replacement, count = re.subn(pattern % re.escape(old), lambda m: m[1] + new + m[2], original)
                    if count != 1 or updated != replacement:
                        return False
                    expected.add(path)
        return bool(expected) and paths == expected
    except (OSError, ValueError, subprocess.SubprocessError):
        return False


def ancestor_native_jobs(repo, source, required):
    """Use a successful *code* PR receipt for the exact merged tree.

    Neither a metadata-only run, a skipped native job, nor a push-only check
    can supply the protected PR receipt. A different tree fails closed.
    """
    parents = git("show", "-s", "--format=%P", source).split()
    match = re.fullmatch(r"Merge pull request #([1-9][0-9]*) from .+", git("show", "-s", "--format=%s", source))
    if len(parents) != 2 or not match:
        return False
    number = match[1]
    head = parents[1]
    endpoint = f"repos/{repo}/actions"
    runs = actions_api(f"{endpoint}/workflows/ci.yml/runs?event=pull_request&head_sha={head}&per_page=100")
    title = re.compile(rf"PR {number} ([0-9a-f]{{40}}) code")
    matches = [r for r in runs["workflow_runs"] if r.get("head_sha") == head and title.fullmatch(r.get("display_title", ""))]
    if not matches:
        return False
    run = max(matches, key=lambda r: r["id"])
    if run.get("event") != "pull_request" or run.get("status") != "completed" or run.get("conclusion") != "success":
        return False
    # A recent receipt avoids carrying old time-sensitive tests into a later
    # release. No user-supplied timestamp or arbitrary receipt file.
    age = time.time() - datetime.fromisoformat(run["updated_at"].replace("Z", "+00:00")).timestamp()
    if not 0 <= age <= 24 * 3600:
        return False
    merge = title.fullmatch(run["display_title"])[1]
    commit = actions_api(f"repos/{repo}/commits/{merge}")
    if (commit.get("sha") != merge or [p["sha"] for p in commit["parents"]] != parents
            or commit["commit"]["tree"]["sha"] != git("rev-parse", source + "^{tree}")):
        return False
    path = f"{endpoint}/runs/{run['id']}/attempts/{run['run_attempt']}/jobs?per_page=100"
    jobs = actions_api(path)["jobs"]
    skipped = False
    for name in {"changes", "tooling", "alignment-check", *required}:
        found = [j for j in jobs if j["name"] == name]
        if len(found) != 1 or found[0].get("status") != "completed":
            return False
        if name in required and found[0].get("conclusion") == "skipped":
            skipped = True
        elif found[0].get("conclusion") != "success":
            return False
    if skipped:
        return "skipped"  # Only a successful protected registration may be traversed.
    print(f"Reusing native CI {run['id']} (source={source}, exact merge={merge}, jobs={','.join(sorted(required))})", file=sys.stderr)
    return True


def registration_receipt(repo, base, head, required, *, event=None):
    """Bound ancestry to consecutive exact version registrations only."""
    try:
        if not required or git("rev-parse", head + "^1") != git("rev-parse", base) or not registration_only(base, head):
            return False
        if "esp8266/VERSION" in git("diff", "--name-only", base, head).splitlines():
            return False  # Firmware version is compiled into its image; retain build.
        if event == "push":
            # On main the registration PR has itself finished. Its exact
            # protected merge may already have run native CI (e.g. the base
            # changed workflow); reuse that stronger evidence directly.
            registration = ancestor_native_jobs(repo, head, required)
            if registration is True:
                return True
            if registration != "skipped":
                return False  # Never ignore a failed/missing registration run.
        if native_receipt(repo, base, required):
            return True
        print("Version registration has no recent exact protected native receipt; running normal CI", file=sys.stderr)
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError):
        pass  # Missing evidence never suppresses the normal checks.
    return False


def native_receipt(repo, source, required):
    """Find a recent, protected receipt; traverse only verified registrations."""
    try:
        for _ in range(5):
            receipt = ancestor_native_jobs(repo, source, required)
            if receipt is True:
                return True
            if receipt != "skipped":
                return False
            parent = git("rev-parse", source + "^1")
            if not registration_only(parent, source):
                return False
            source = parent
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError):
        pass
    return False


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base")
    parser.add_argument("--native-receipt", choices=("windows", "macos"))
    parser.add_argument("--head", default="HEAD")
    args = parser.parse_args()
    if args.native_receipt:
        # The native entry point already requires the clean exact checkout.
        # No environment flag or supplied JSON can replace the live GH receipt.
        if (not re.fullmatch(r"[0-9a-f]{40}", args.head)
                or git("rev-parse", "HEAD") != args.head
                or git("status", "--porcelain")
                or git("remote", "get-url", "origin").removesuffix(".git") not in
                ("https://github.com/yaoyouzhong/AI-bot", "git@github.com:yaoyouzhong/AI-bot")):
            return 1
        return 0 if native_receipt("yaoyouzhong/AI-bot", args.head, {args.native_receipt}) else 1
    if args.base is None:
        parser.error("--base required for CI scope")
    number = os.environ.get("METADATA_PR")
    if number and verified_pr_run(os.environ["GITHUB_REPOSITORY"], number, args.head, os.environ["GITHUB_SHA"]):
        result = classify([])
    else:
        # Classify the actual tested tree, not merely the PR branch tip.
        target = os.environ.get("GITHUB_SHA", args.head)
        result = changed(args.base, target)
        repo = os.environ.get("GITHUB_REPOSITORY")
        required = {key for key in ("windows", "macos") if result[key]}
        if repo and registration_receipt(repo, args.base, target, required, event=os.environ.get("GITHUB_EVENT_NAME")):
            for key in required:
                result[key] = False
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            for key, value in result.items():
                output.write(f"{key}={str(value).lower()}\n")
    print(json.dumps(result))


if __name__ == "__main__":
    sys.exit(main())
