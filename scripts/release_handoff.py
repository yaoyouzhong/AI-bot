"""Render the current sealed candidates and update one release PR comment."""
import json
from pathlib import Path
import re
import tempfile

from artifact_names import ESP_FLASH_TEMPLATE, resolve
from github_cli import run_cli
import release_pipeline as pipeline


MARKER = "<!-- aibot-release-candidate-handoff -->"


def render(entries):
    verified = []
    for entry in entries:
        directory = Path(entry["directory"])
        acceptance = Path(entry["acceptance"])
        source = entry.get("expected_source")
        if acceptance.exists():
            candidate, record, pending = pipeline.readiness(directory, acceptance, expected_source=source)
        else:
            candidate = pipeline.verify(directory, expected_source=source)
            record, pending = {"checks": {}}, candidate["requiredChecks"]
        verified.append((directory, candidate, record, pending))
    return render_verified(verified)


def render_verified(verified):
    lines = [MARKER, "## 当前发布候选", "",
             "| 组件 / 平台 | 候选 ID / 源码提交 | 安装或升级原包 / SHA-256 | 验收状态 |",
             "| --- | --- | --- | --- |"]
    for directory, candidate, record, pending in verified:
        component = candidate["component"]
        scope = candidate["desktopPlatform"] if component == "bridge" else component
        keys = {"all": ("windows", "macos"), "windows": ("windows",), "macos": ("macos",),
                "esp8266": ("esp8266",), "tab5": ("tab5-first", "tab5-upgrade")}[scope]
        assets = [resolve(directory, key, candidate["version"]) for key in keys]
        if component == "esp8266":
            flash = ESP_FLASH_TEMPLATE.format(version=candidate["version"])
            if flash in candidate["files"]:
                assets.insert(0, flash)
        files = "<br>".join(f"{name}<br><code>{candidate['files'][name]['sha256']}</code>" for name in assets)
        checks = []
        for check in candidate["requiredChecks"]:
            result = record["checks"].get(check, {}).get("result")
            if check in pending and result not in ("failed", "deferred"):
                result = "pending"
            checks.append(f"{check} · {result}")
        lines.append(f"| {component} {candidate['version']} / {scope} | <code>{candidate['candidateId']}</code>"
                     f"<br><code>{candidate['sourceCommit']}</code> | {files} | {'<br>'.join(checks)} |")
    return "\n".join(lines) + "\n"


def update_pr(repository, number, body):
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository):
        raise ValueError("Invalid GitHub repository")
    if type(number) is not int or number < 1:
        raise ValueError("Expected a positive release PR number")
    def api(path, *args):
        return json.loads(run_cli(["api", path, *args], timeout=90).stdout)
    pr = api(f"repos/{repository}/pulls/{number}")
    if pr["base"]["ref"] != "main":
        raise ValueError("Release handoff PR must target main")
    author = api("user")["login"]
    endpoint = f"repos/{repository}/issues/{number}/comments"
    # Explicit pages work even on old gh clients without --slurp.
    comments = []
    for page in range(1, 101):
        rows = api(endpoint + f"?per_page=100&page={page}")
        if not isinstance(rows, list) or len(rows) > 100:
            raise ValueError("Invalid release handoff comment page")
        comments.extend(rows)
        if len(rows) < 100:
            break
    else:
        raise ValueError("Release handoff pagination limit reached")
    matches = [c for c in comments if c["user"]["login"] == author
               and (c["body"] or "").startswith(MARKER + "\n")]
    if len(matches) > 1:
        raise ValueError("Multiple current-candidate comments exist on this PR")
    if matches and matches[0]["body"] == body:
        return matches[0]["html_url"]
    if matches:
        endpoint = f"repos/{repository}/issues/comments/{matches[0]['id']}"
    with tempfile.TemporaryDirectory() as tmp:
        payload = Path(tmp) / "comment.json"
        payload.write_text(json.dumps({"body": body}), encoding="utf-8")
        result = api(endpoint, "--method", "PATCH" if matches else "POST", "--input", str(payload))
    return result["html_url"]
