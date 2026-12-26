"""Refresh the product download catalog in a version-specific closeout PR."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from github_cli import run_cli
from product_release import valid_product_tag

GENERATED_DOWNLOADS = ("download-catalog.json", "update-index.json", "DOWNLOADS.md", "DOWNLOADS.en.md", "README.md", "README.en.md")


def git(root, *args):
    return subprocess.check_output(["git", "-C", str(root), *args]).decode("utf-8").strip()


def find_pr(repository, branch):
    fields = "state,url,isCrossRepository,headRefName"
    rows = json.loads(run_cli(["pr", "list", "--repo", repository, "--base", "main", "--head", branch,
                               "--state", "all", "--json", fields], timeout=60).stdout)
    rows = [r for r in rows if not r["isCrossRepository"] and r["headRefName"] == branch]
    if len(rows) > 1 or (rows and rows[0]["state"] == "CLOSED"):
        raise ValueError(f"Review existing closeout PR history for {branch} before retrying")
    return rows[0] if rows else None


def refresh_downloads(script_root, checkout, product_tag):
    for name in (*GENERATED_DOWNLOADS, "gallery-hd-downloads.json"):
        path = checkout / name
        if name == "update-index.json" and not path.exists() and not path.is_symlink():
            continue  # First closeout after introducing the optional index.
        if path.is_symlink() or not path.is_file():
            raise ValueError("Expected a regular download document: " + name)
    for step in ("refresh", "sync"):
        subprocess.run([sys.executable, str(script_root / "scripts/download_catalog.py"),
                        step, "--root", str(checkout)], cwd=checkout, check=True)
    catalog = json.loads((checkout / "download-catalog.json").read_text(encoding="utf-8"))
    if not any(item["tag"] == product_tag for item in catalog["downloads"].values()):
        raise ValueError("Refreshed public catalog has no download from " + product_tag)
    # Both bilingual homepage blocks must reflect the same latest *public*
    # product, while preserving historic prose, images, and install instructions.
    for mode in ("sync", "check"):
        subprocess.run([sys.executable, str(script_root / "scripts/homepage_release.py"),
                        mode, "--root", str(checkout), "--tag", product_tag], cwd=checkout, check=True)
    subprocess.run([sys.executable, str(script_root / "scripts/download_catalog.py"),
                    "check", "--root", str(checkout)], cwd=checkout, check=True)


def closeout_pr(root, repository, tag):
    if not valid_product_tag(tag):
        raise ValueError("Expected the public product tag, such as v1.0.47")
    remote = git(root, "remote", "get-url", "origin")
    if remote.removesuffix(".git") not in (f"https://github.com/{repository}", f"git@github.com:{repository}"):
        raise ValueError("Git origin and closeout repository disagree")
    release = json.loads(run_cli(["release", "view", tag, "--repo", repository,
                                  "--json", "tagName,isDraft,isPrerelease"], timeout=60).stdout)
    if release != {"tagName": tag, "isDraft": False, "isPrerelease": False}:
        raise ValueError("A verified public product release is required for closeout")
    branch = "codex/closeout-" + tag
    existing = find_pr(repository, branch)
    if existing and existing["state"] == "MERGED":
        return {"pullRequest": existing["url"], "state": "merged"}
    # Fail before clone/refresh when the publisher lacks its configured identity.
    # Never set global defaults or invent a name/email.
    try:
        author_name = git(root, "config", "--get", "user.name")
        author_email = git(root, "config", "--get", "user.email")
    except subprocess.CalledProcessError:
        raise ValueError("Configure the real Git commit identity for this checkout before closeout") from None
    if not author_name or not author_email:
        raise ValueError("Configure the real Git commit identity for this checkout before closeout")
    # Start from the remote PR tip on retry, including any editorial commits.
    # A sparse, disposable clone keeps the publisher's index and workspace intact.
    with tempfile.TemporaryDirectory(prefix="aibot-closeout-") as temporary:
        checkout = Path(temporary) / "repo"
        git(root, "clone", "--quiet", "--shared", "--no-checkout", str(root), str(checkout))
        git(checkout, "remote", "set-url", "origin", remote)
        git(checkout, "fetch", "--quiet", "--no-tags", "origin", "refs/heads/main")
        base = git(checkout, "rev-parse", "FETCH_HEAD")
        ref = "refs/heads/" + branch
        remote_branch = git(checkout, "ls-remote", "--heads", "origin", ref)
        tip = base
        marker = "AI-bot-Closeout: " + tag
        if remote_branch:
            git(checkout, "fetch", "--quiet", "--no-tags", "origin", ref)
            tip = git(checkout, "rev-parse", "FETCH_HEAD")
            history = git(checkout, "log", "--format=%B", base + ".." + tip)
            if marker not in history.splitlines():
                raise ValueError("Existing closeout branch lacks this product's identity: " + branch)
        elif existing:
            raise ValueError("Open closeout PR has lost its source branch")
        git(checkout, "sparse-checkout", "set", "--cone")
        git(checkout, "checkout", "--quiet", "--detach", tip)
        refresh_downloads(root, checkout, tag)
        git(checkout, "add", "--", *GENERATED_DOWNLOADS)
        if git(checkout, "diff", "--cached", "--name-only"):
            git(checkout, "diff", "--cached", "--check")
            hooks = git(root, "rev-parse", "--path-format=absolute", "--git-path", "hooks")
            # Use the publishing device's configured identity and origin hook.
            git(checkout, "-c", "core.hooksPath=" + hooks,
                "-c", "user.name=" + author_name,
                "-c", "user.email=" + author_email,
                "commit", "-m", "Sync published downloads and homepage summary for " + tag, "-m", marker)
        elif not remote_branch:
            return {"state": "already-current"}
        head = git(checkout, "rev-parse", "HEAD")
        subprocess.run([sys.executable, str(root / "scripts/check_commit_origin.py"),
                        "--base", base, "--head", head], cwd=checkout, check=True)
        if head != tip:
            git(checkout, "push", "origin", "HEAD:" + ref)
        if not existing:
            body = Path(temporary) / "pr.md"
            body.write_text(f"同步 {tag} 已公开附件的下载目录及中英文最新更新摘要。\n\n"
                            "发布收尾仍待以下记录（不能以自动摘要检查代替）：\n"
                            "- [ ] GitHub / Gitee 各自中英文主页：版本、摘要、功能、下载、安装与升级说明核对，提供链接及结果。\n"
                            "- [ ] 截图与宣传视频逐项评估：受影响部分更新，未变内容复用并说明原因；记录来源/许可/摘要。\n"
                            "- [ ] 两站中英文公开页访客实际渲染、下载链接、截图显示及视频播放起步；阻塞（含 TLS）记为待验。\n"
                            "- [ ] 本次安装、设备和其他未验边界及原包摘要。\n",
                            encoding="utf-8")
            created = run_cli(["pr", "create", "--repo", repository, "--base", "main", "--head", branch,
                               "--title", "同步 " + tag + " 下载与发布收尾", "--body-file", str(body)],
                              check=False, timeout=120)
            # An interrupted or concurrent create may already have opened the PR.
            existing = find_pr(repository, branch)
            if not existing:
                raise ValueError(f"Closeout branch is ready; retry opening {branch} (gh exit {created.returncode})")
        return {"state": existing["state"].lower(), "pullRequest": existing["url"], "branch": branch}
