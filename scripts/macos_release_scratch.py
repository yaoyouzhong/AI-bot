"""Own a macOS release task directory until its child process exits."""

import argparse
import errno
import fcntl
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import subprocess
import sys


LEASE_MARKER = b"AI-bot macOS release scratch v1\n"
LEASE_NAME = re.compile(r"mac-[0-9a-f]{12}\.lease")


def scratch_root(repo):
    artifacts = repo / "artifacts"
    scratch = artifacts / "scratch"
    for directory in (artifacts, scratch):
        directory.mkdir(exist_ok=True)
        if not stat.S_ISDIR(directory.lstat().st_mode):
            raise ValueError(f"Expected a real directory: {directory}")
    return scratch


def lease_claim(info):
    return LEASE_MARKER + f"{info.st_dev}:{info.st_ino}\n".encode("ascii")


def clear_scratch(lease_path):
    task = lease_path.with_suffix("")
    flags = os.O_RDWR | os.O_NOFOLLOW | os.O_NONBLOCK
    with os.fdopen(os.open(lease_path, flags), "rb") as lease:
        info = os.fstat(lease.fileno())
        if not stat.S_ISREG(info.st_mode):
            return
        fcntl.flock(lease, fcntl.LOCK_EX | fcntl.LOCK_NB)
        # An open fd may refer to a lease another worker already removed.
        if not os.path.samestat(info, lease_path.lstat()):
            return
        claim = lease.read(128)
        if not re.fullmatch(re.escape(LEASE_MARKER) + rb"[0-9]+:[0-9]+\n", claim):
            return
        try:
            info = task.lstat()
        except FileNotFoundError:
            pass
        else:
            if claim != lease_claim(info) or not stat.S_ISDIR(info.st_mode):
                raise ValueError(f"Task directory does not match its release lease: {task}")
            if not shutil.rmtree.avoids_symlink_attacks:
                raise ValueError(f"Cannot safely remove task directory: {task}")
            # SwiftPM uses links; remove them without following them outside the task.
            shutil.rmtree(task)
        if os.path.lexists(task):
            raise OSError(f"Release scratch directory still exists: {task}")
        lease_path.unlink()


def retry_abandoned_tasks(root):
    for path in root.iterdir():
        if not LEASE_NAME.fullmatch(path.name):
            continue
        try:
            clear_scratch(path)
        except (FileNotFoundError, BlockingIOError):
            continue
        except (OSError, ValueError) as error:
            if getattr(error, "errno", None) != errno.ELOOP:
                print(f"Mac release scratch cleanup pending: {error}", file=sys.stderr)


def run_task(root, command, output, *, preflight_only=False):
    retry_abandoned_tasks(root)
    task = root / f"mac-{secrets.token_hex(6)}"
    lease_path = task.with_suffix(".lease")
    claimed = False
    try:
        with lease_path.open("xb") as lease:
            fcntl.flock(lease, fcntl.LOCK_EX)
            try:
                task.mkdir(mode=0o700)
            except OSError:
                lease_path.unlink()
                raise
            lease.write(lease_claim(task.lstat()))
            lease.flush()
            claimed = True
            # A worker inherits the lease even if its supervisor is interrupted.
            child = subprocess.Popen(
                [*command, "--scratch-task", str(task), str(output), *(["--preflight-only"] if preflight_only else [])],
                pass_fds=(lease.fileno(),),
            )
            return child.wait()
    finally:
        if claimed:
            # Reopen only after closing the supervisor's fd. A live descendant
            # that inherited it still holds the lock and must not lose its files.
            try:
                clear_scratch(lease_path)
            except FileNotFoundError:
                pass
            except BlockingIOError:
                raise ValueError(f"Release scratch cleanup deferred while worker is active: {task}") from None
            if os.path.lexists(task) or os.path.lexists(lease_path):
                raise OSError(f"Release scratch directory or lease still exists: {task}")
            print(f"MAC_RELEASE_SCRATCH_CLEAN_OK path={task}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repo", type=Path)
    parser.add_argument("script", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--preflight-only", action="store_true")
    args = parser.parse_args()
    try:
        repo = args.repo.resolve()
        output = args.output.resolve()
        root = scratch_root(repo)
        if output.is_relative_to(root):
            raise ValueError(f"Release output must be outside scratch: {output}")
        result = run_task(root, ["bash", str(args.script.resolve())], output, preflight_only=args.preflight_only)
        return 128 - result if result < 0 else result
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
