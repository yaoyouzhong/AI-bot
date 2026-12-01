"""Run the fast checks on the commits about to enter a pull request."""
import argparse
from pathlib import Path
import shlex
import subprocess
import sys

from check_commit_origin import check as check_origin
from check_public_content import VIDEO_SECTIONS, findings, homepage_video_findings


def git(*args):
    return subprocess.check_output(["git", *args])


def revision(ref):
    return git("rev-parse", "--verify", "--end-of-options", ref + "^{commit}").decode().strip()


def install_hook():
    path = Path(git("rev-parse", "--path-format=absolute", "--git-path", "hooks/pre-push").decode().strip())
    common = Path(git("rev-parse", "--path-format=absolute", "--git-common-dir").decode().strip()).resolve()
    if path.parent.resolve() != common / "hooks":
        raise ValueError("The configured hooks directory is shared or external; leave its hooks in place")
    python = shlex.quote(Path(sys.executable).as_posix())
    content = ("#!/bin/sh\n# AI-bot PR preflight\n"
               "test \"$1\" = origin || exit 0\n"
               "test -f scripts/pr_preflight.py || exit 0\n"
               f"exec {python} -B scripts/pr_preflight.py --hook-input\n")
    if path.exists() or path.is_symlink():
        if path.is_file() and not path.is_symlink() and path.read_bytes() == content.encode():
            return
        raise ValueError(f"Existing hook preserved at {path}; call pr_preflight.py from your existing integration")
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("x", encoding="utf-8", newline="\n") as hook:
        hook.write(content)
    path.chmod(0o755)


def check_push(stdin):
    heads = set()
    for line in stdin:
        _, local, remote, _ = line.split()
        if remote.startswith("refs/heads/") and local.strip("0"):
            heads.add(local)
    if heads:
        # Check the actual target main, even in a newly created checkout.
        git("fetch", "--quiet", "--no-tags", "origin", "refs/heads/main")
        base = revision("FETCH_HEAD")
        for head in sorted(heads):
            if subprocess.run(["git", "merge-base", "--is-ancestor", head, base]).returncode != 0:
                preflight(base, head)


def preflight(base, head):
    base, head = revision(base), revision(head)
    policy_paths = ["scripts/check_public_content.py", "licenses/materials.json", "tab5/0.2.318-ui/FILES.sha256"]
    if git("diff", "--name-only", head, "--", *policy_paths):
        raise ValueError("Run from a checkout containing the exact committed public-content rules for " + head)
    ancestor = git("merge-base", base, head).decode().strip()
    count = check_origin(base, head)
    subprocess.run(["git", "diff", "--check", ancestor, head], check=True)
    raw = git("diff", "--no-renames", "--raw", "--no-abbrev", "-z", ancestor, head)
    fields = raw.split(b"\0")[:-1]
    changed = set()
    touched = set()
    errors = []
    for header, name in zip(fields[::2], fields[1::2]):
        path = name.decode("utf-8")
        touched.add(path)
        _, mode, _, oid, status = header.decode().split()
        if status == "D":
            continue
        changed.add(path)
        if mode not in ("100644", "100755"):
            errors.append(f"{path}: review non-regular file")
            continue
        data = git("cat-file", "blob", oid)
        errors.extend(f"{path}:{line}: {rule}" for rule, line in findings(path, data))
    if touched.intersection(VIDEO_SECTIONS):
        readmes = {p: git("show", head + ":" + p).decode("utf-8") for p in VIDEO_SECTIONS}
        errors.extend(f"{p}: {rule}" for p, rule in homepage_video_findings(readmes))
    if errors:
        raise ValueError("\n".join(errors))
    desktop = git("diff", "--name-only", "-z", ancestor, head, "--", "windows-app", "mac-app")
    if desktop and not any(Path(p).match("docs/development/*-HANDOFF-*.md") for p in changed):
        print("Desktop changes: check whether this PR needs a scenario handoff in docs/development/.")
    print(f"PR_PREFLIGHT_OK commits={count} changedFiles={len(changed)} head={head[:12]}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--install-hook", action="store_true", help="install in the repository hook directory if vacant")
    parser.add_argument("--hook-input", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument("--base", default="origin/main")
    parser.add_argument("--head", default="HEAD")
    args = parser.parse_args()
    try:
        if args.install_hook:
            install_hook()
        elif args.hook_input:
            check_push(sys.stdin)
        else:
            preflight(args.base, args.head)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"PR_PREFLIGHT_FAILED: {error}\n")


if __name__ == "__main__":
    main()
