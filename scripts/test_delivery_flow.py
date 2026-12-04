"""Offline regressions for push checks, published-catalog PR retries and handoff."""
from contextlib import chdir
from copy import deepcopy
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

import ci_scope
import pr_preflight
import release_closeout
import release_handoff
import release_pipeline as pipeline
import test_release_pipeline as fixtures


def git(root, *args):
    return subprocess.check_output(["git", "-C", str(root), *args], text=True).strip()


class MetadataCITests(unittest.TestCase):
    def test_only_verified_merge_and_successful_required_job_can_be_reused(self):
        head, merge = "a" * 40, "b" * 40
        run = {"head_sha": head, "display_title": f"PR 90 {merge} code", "id": 123,
               "status": "completed", "conclusion": "success", "run_attempt": 2}
        def verify(*responses):
            with patch.object(ci_scope, "actions_api", side_effect=responses), patch.object(ci_scope.time, "sleep"):
                return ci_scope.verified_pr_run("owner/repo", 90, head, merge)
        success = {"jobs": [{"name": "alignment-check", "conclusion": "success"}]}
        self.assertTrue(verify({"workflow_runs": [dict(run, status="in_progress")]}, run, success))
        for title in (f"PR 91 {merge} code", f"PR 90 {head} code", f"PR 90 {merge} metadata"):
            self.assertFalse(verify({"workflow_runs": [dict(run, display_title=title)]}))
        for result in ("failure", "cancelled", "skipped"):
            with self.assertRaisesRegex(ValueError, result):
                verify({"workflow_runs": [dict(run, conclusion=result)]})
        with self.assertRaisesRegex(ValueError, "no successful required check"):
            verify({"workflow_runs": [run]}, {"jobs": [{"name": "alignment-check", "conclusion": "skipped"}]})


class DeliveryTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.tmp = Path(temporary.name)
        self.repo = self.tmp / "local"
        self.repo.mkdir()
        git(self.repo, "init", "-q", "-b", "main")
        git(self.repo, "config", "user.name", "Release Fixture")
        git(self.repo, "config", "user.email", "fixture@example.org")
        self.hooks = self.repo / ".git/hooks"
        git(self.repo, "config", "core.hooksPath", str(self.hooks))
        self.origin = "AutoLoop-Source-Platform: windows\nAutoLoop-Source-Device: test-fixture"
        (self.repo / "README.md").write_text("Initial prose\n")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-qm", "initial", "-m", self.origin)
        self.base = git(self.repo, "rev-parse", "HEAD")

    def test_preflight_reads_committed_bytes_and_reports_the_bad_commit(self):
        image = self.repo / "new.png"
        image.write_bytes(b"unreviewed")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-qm", "missing origin")
        with chdir(self.repo):
            with self.assertRaisesRegex(ValueError, git(self.repo, "rev-parse", "--short=12", "HEAD")):
                pr_preflight.preflight(self.base, "HEAD")
            git(self.repo, "commit", "--amend", "-qm", "add screenshot", "-m", self.origin)
            image.unlink()
            with self.assertRaisesRegex(ValueError, "new.png:0: unreviewed"):
                pr_preflight.preflight(self.base, "HEAD")
            git(self.repo, "rm", "--cached", "new.png")
            (self.repo / "feature.txt").write_text("updated\n")
            git(self.repo, "add", ".")
            git(self.repo, "commit", "--amend", "-qm", "change", "-m", self.origin)
            pr_preflight.preflight(self.base, "HEAD")

    def test_hook_installation_reuses_own_hook_and_preserves_other_integrations(self):
        with chdir(self.repo):
            pr_preflight.install_hook()
            pr_preflight.install_hook()
            hook = self.hooks / "pre-push"
            hook.write_text("# existing user hook\n")
            with self.assertRaisesRegex(ValueError, "Existing hook preserved"):
                pr_preflight.install_hook()
            self.assertEqual(hook.read_text(), "# existing user hook\n")

    def test_normal_push_is_stopped_before_unreviewed_material_leaves_the_checkout(self):
        scripts = self.repo / "scripts"
        scripts.mkdir()
        for name in ("pr_preflight.py", "check_commit_origin.py", "check_public_content.py"):
            shutil.copy(pipeline.ROOT / "scripts" / name, scripts)
        (self.repo / "licenses").mkdir()
        (self.repo / "licenses/materials.json").write_text('{"sourceAssets": {}}')
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-qm", "install tooling", "-m", self.origin)
        remote = self.tmp / "push.git"
        git(self.repo, "clone", "--bare", "-q", str(self.repo), str(remote))
        git(self.repo, "remote", "add", "origin", str(remote))
        git(self.repo, "switch", "-qc", "codex/fixture")
        with chdir(self.repo):
            pr_preflight.install_hook()
        (self.repo / "unreviewed.png").write_bytes(b"unreviewed")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-qm", "add image", "-m", self.origin)
        failed = subprocess.run(["git", "push", "origin", "HEAD:refs/heads/codex/fixture"], cwd=self.repo,
                                capture_output=True, text=True)
        self.assertNotEqual(failed.returncode, 0)
        self.assertIn("unreviewed-binary-or-artwork", failed.stderr + failed.stdout)
        self.assertEqual(git(remote, "branch", "--list", "codex/fixture"), "")
        git(self.repo, "rm", "unreviewed.png")
        (self.repo / "text.md").write_text("Reviewed change\n")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "--amend", "-qm", "add docs", "-m", self.origin)
        git(self.repo, "push", "origin", "HEAD:refs/heads/codex/fixture")
        self.assertEqual(git(remote, "rev-parse", "codex/fixture"), git(self.repo, "rev-parse", "HEAD"))

    def test_closeout_recovers_after_push_preserving_editorial_and_local_changes(self):
        repo, tag = self.repo, "v1.0.48"
        branch = "codex/closeout-" + tag
        bare = self.tmp / "remote.git"
        git(repo, "clone", "--bare", "-q", str(repo), str(bare))
        git(repo, "remote", "add", "origin", "https://github.com/owner/repo.git")
        (repo / "scripts").mkdir()
        shutil.copy(pipeline.ROOT / "scripts/check_commit_origin.py", repo / "scripts")
        (repo / "private").write_text("local")
        git(repo, "add", "private")
        hook = self.hooks / "commit-msg"
        hook.write_text('#!/bin/sh\nprintf "\\nAutoLoop-Source-Platform: windows\\nAutoLoop-Source-Device: test-fixture\\n" >> "$1"\n', newline="\n")
        hook.chmod(0o755)
        state = {"pr": None, "create": 0, "value": "v1"}
        # Redirect just the network transport to a bare repository.
        real_git = release_closeout.git
        def local_git(root, *args):
            if args[:3] == ("remote", "set-url", "origin"):
                args = (*args[:3], str(bare))
            return real_git(root, *args)
        def refresh(_, checkout, product_tag):
            self.assertEqual(product_tag, tag)
            (checkout / "DOWNLOADS.md").write_text(state["value"] + "\n", newline="\n")
            for name in release_closeout.GENERATED_DOWNLOADS:
                if not (checkout / name).exists():
                    (checkout / name).write_text("fixture\n")
        def gh(args, **kwargs):
            if args[:2] == ["release", "view"]:
                result = {"tagName":tag, "isDraft":False, "isPrerelease":False}
            elif args[:2] == ["pr", "list"]:
                result = [state["pr"]] if state["pr"] else []
            elif args[:2] == ["pr", "create"]:
                state["create"] += 1
                if state["create"] == 1:
                    raise TimeoutError("interrupted after branch push")
                state["pr"] = {"state":"OPEN", "url":"https://example.org/pull/1",
                               "headRefName":branch, "isCrossRepository":False}
                result = {}
            else:
                self.fail(args)
            return SimpleNamespace(stdout=json.dumps(result).encode(), returncode=0)

        with patch.object(release_closeout, "git", side_effect=local_git), patch.object(release_closeout, "refresh_downloads", side_effect=refresh), patch.object(release_closeout, "run_cli", side_effect=gh):
            def close():
                return release_closeout.closeout_pr(repo, "owner/repo", tag)
            with self.assertRaises(TimeoutError):
                close()
            original_tip = git(bare, "rev-parse", branch)
            self.assertEqual(close()["state"], "open")
            self.assertEqual(original_tip, git(bare, "rev-parse", branch))
            editor = self.tmp / "editor"
            git(repo, "clone", "-q", "-b", branch, str(bare), str(editor))
            (editor / "README.md").write_text("Reviewed installation steps\n")
            git(editor, "add", "README.md")
            git(editor, "-c", "user.name=Editor", "-c", "user.email=editor@example.org",
                "commit", "-qm", "Document setup", "-m", self.origin)
            git(editor, "push", "-q", "origin", branch)
            state["value"] = "v2"
            self.assertEqual(close()["pullRequest"], "https://example.org/pull/1")
            self.assertEqual(git(bare, "show", branch + ":README.md"), "Reviewed installation steps")
            self.assertEqual(git(bare, "show", branch + ":DOWNLOADS.md"), "v2")
            state["pr"]["state"] = "MERGED"
            self.assertEqual(close()["state"], "merged")
        self.assertEqual(state["create"], 2)  # one interrupted call, one PR
        self.assertEqual(git(bare, "rev-parse", "main"), self.base)
        self.assertEqual(git(repo, "diff", "--cached", "--name-only"), "private")


class HandoffTests(unittest.TestCase):
    def test_hash_bound_table_through_normal_cli_before_and_after_acceptance(self):
        fixture = fixtures.CandidateTests(methodName="runTest")
        fixture.setUp()
        self.addCleanup(fixture.doCleanups)
        folder, candidate = fixture.candidate(platform="windows")
        acceptance = fixture.root / "checks.json"
        plan = fixture.root / "plan.json"
        pipeline.write(plan, {"schemaVersion":1, "repository":"owner/repo", "releasePr":85,
                              "candidates":[{"directory":folder.name, "acceptance":acceptance.name}]})
        def render():
            return subprocess.check_output([sys.executable, str(pipeline.ROOT / "scripts/release_pipeline.py"),
                                            "handoff", str(plan)], encoding="utf-8", env={
                                                **os.environ, "PYTHONIOENCODING":"utf-8"})
        first = render()
        self.assertIn(candidate["sourceCommit"], first)
        self.assertIn(candidate["candidateId"], first)
        self.assertIn("windows-install-startup · pending", first)
        pipeline.record(folder, acceptance, "windows-install-startup", "deferred", "private evidence", reason="private reason")
        current = render()
        self.assertIn("windows-install-startup · deferred", current)
        self.assertNotIn("private evidence", current)
        data = pipeline.read(acceptance)
        data["sourceCommit"] = "f" * 40
        pipeline.write(acceptance, data)
        with self.assertRaises(subprocess.CalledProcessError):
            render()

    def test_refresh_updates_one_comment_by_the_publisher(self):
        comments, actions = [], []
        def gh(args, **_):
            path = args[1]
            if path == "user":
                value = {"login":"publisher"}
            elif "/pulls/" in path:
                value = {"base":{"ref":"main"}}
            elif "?per_page=100&page=" in args[1]:
                value = deepcopy(comments)
            else:
                method = args[args.index("--method") + 1]
                actions.append(method)
                body = json.loads(Path(args[args.index("--input") + 1]).read_text())["body"]
                value = {"body":body, "html_url":"url", "id":1, "user":{"login":"publisher"}}
                comments[:] = [value]
            return SimpleNamespace(stdout=json.dumps(value).encode())
        with patch.object(release_handoff, "run_cli", side_effect=gh):
            for content in ("pending", "passed", "passed"):
                release_handoff.update_pr("owner/repo", 85, release_handoff.MARKER + "\n" + content)
        self.assertEqual(actions, ["POST", "PATCH"])

    def test_handoff_paginates_without_slurp_and_does_not_duplicate(self):
        pages=[]
        body=release_handoff.MARKER+"\ncurrent"
        def gh(args,**kwargs):
            path=args[1]
            self.assertNotIn("--slurp",args)
            self.assertNotIn("--method",args)
            if path=="user":value={"login":"publisher"}
            elif "/pulls/" in path:value={"base":{"ref":"main"}}
            elif path.endswith("page=1"):
                pages.append(1);value=[{"user":{"login":"other"},"body":"historical"} for _ in range(100)]
            elif path.endswith("page=2"):
                pages.append(2);value=[{"user":{"login":"publisher"},"body":body,"html_url":"existing","id":1}]
            else:self.fail(args)
            return SimpleNamespace(stdout=json.dumps(value).encode())
        with patch.object(release_handoff,"run_cli",side_effect=gh):
            self.assertEqual(release_handoff.update_pr("owner/repo",85,body),"existing")
        self.assertEqual(pages,[1,2])


if __name__ == "__main__":
    unittest.main()
