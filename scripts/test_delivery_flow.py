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
import homepage_release
import pr_preflight
import release_closeout
import release_handoff
import release_pipeline as pipeline
import test_release_pipeline as fixtures


def git(root, *args):
    return subprocess.check_output(["git", "-C", str(root), *args], text=True).strip()


class MetadataCITests(unittest.TestCase):
    def test_exact_root_update_index_is_metadata_without_hiding_native_changes(self):
        metadata = {"update-index.json", "download-catalog.json", "README.md", "scripts/ci_scope.py"}
        self.assertEqual({key for key, value in ci_scope.classify(metadata).items() if value}, {"tools", "docs"})
        native = {"windows": "windows-app/AIBotBridge/Program.cs",
                  "macos": "mac-app/Sources/AIBotBridge/Main.swift",
                  "firmware": "esp8266/src/main.cpp"}
        for selected, path in native.items():
            with self.subTest(path=path):
                actual = ci_scope.classify(metadata | {path})
                self.assertTrue(actual[selected])
                self.assertEqual({key for key in native if actual[key]}, {selected})
        for path in ("nested/update-index.json", "update-index.json.bak", "other.json"):
            with self.subTest(path=path):
                actual = ci_scope.classify({path})
                self.assertTrue(all(actual[key] for key in native))

    def test_shared_wire_vectors_select_only_the_desktop_targets(self):
        def targets(path):
            return {name for name, selected in ci_scope.classify([path]).items() if selected}
        self.assertEqual(targets("protocol/fixtures/desktop-wire-v1.json"), {"tools", "windows", "macos"})
        self.assertEqual(targets("tools/bridge-contracts/Program.cs"), {"tools", "windows"})
        self.assertEqual(targets("scripts/test_release_pipeline.py"), {"tools"})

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


class RegistrationCITests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.repo = Path(temp.name)
        git(self.repo, "init", "-qb", "main")
        git(self.repo, "config", "user.name", "Fixture")
        git(self.repo, "config", "user.email", "fixture@example.org")
        self.files = {
            "VERSION": "0.6.45\n",
            "windows-app/AIBotBridge/AIBotBridge.csproj": "<Project><Version>0.6.45</Version></Project>\n",
            "mac-app/Info.plist": "<key>CFBundleShortVersionString</key>\n<string>0.6.45</string>\n",
            "CHANGELOG.md": "# Changelog\n\n## 0.6.45 - 2026-12-10\n\n- Prior\n",
            "CHANGELOG.zh.md": "# 更新\n\n## 0.6.45 - 2026-12-10\n\n- 旧内容\n",
            "windows-app/Program.cs": "original",
            "mac-app/Sources/Main.swift": "original",
        }
        for path, value in self.files.items():
            self.write(path, value)
        self.base = self.commit("base")
        for path, value in self.files.items():
            if path.startswith("CHANGELOG"):
                self.write(path, value.replace("## 0.6.45", "## 0.6.46 - 2026-12-10\n\n- New\n\n## 0.6.45"))
            elif path in {"VERSION", *ci_scope.BRIDGE_MIRRORS}:
                self.write(path, value.replace("0.6.45", "0.6.46"))
        self.head = self.commit("register version")

    def write(self, path, data):
        target = self.repo / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(data, encoding="utf-8", newline="\n")

    def commit(self, subject):
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-qm", subject)
        return git(self.repo, "rev-parse", "HEAD")

    def test_only_exact_registration_is_eligible(self):
        with chdir(self.repo):
            self.assertTrue(ci_scope.registration_only(self.base, self.head))
            for path, value in [
                ("windows-app/Program.cs", "changed"),
                ("mac-app/Sources/Main.swift", "changed"),
                ("windows-app/AIBotBridge/AIBotBridge.csproj", "<Project><Version>0.6.46</Version><Other>changed</Other></Project>\n"),
                ("mac-app/Info.plist", "<key>CFBundleShortVersionString</key>\n<string>0.6.46</string>\n<key>Other</key>"),
                ("CHANGELOG.md", "# rewritten history\n\n## 0.6.46 - 2026-12-10\n- New\n"),
                ("VERSION", "0.6.44\n"),
                (".github/workflows/ci.yml", "changed"),
                ("scripts/build.py", "changed"),
                ("release-manifest.json", "{}"),
            ]:
                with self.subTest(path=path):
                    git(self.repo, "reset", "--hard", self.head)
                    self.write(path, value)
                    self.assertFalse(ci_scope.registration_only(self.base, self.commit("mixed")))
            git(self.repo, "reset", "--hard", self.head)
            git(self.repo, "update-index", "--chmod=+x", "mac-app/Info.plist")
            git(self.repo, "commit", "-qm", "mode")
            self.assertFalse(ci_scope.registration_only(self.base, "HEAD"))

    def test_entry_point_selects_tools_and_falls_back_on_missing_evidence(self):
        with chdir(self.repo):
            for receipt in (True, False):
                with patch.object(ci_scope, "native_receipt", return_value=receipt), patch.dict(os.environ, {
                    "GITHUB_REPOSITORY": "owner/repo", "GITHUB_SHA": self.head,
                    "GITHUB_EVENT_NAME": "pull_request",
                    "METADATA_PR": "", "GITHUB_OUTPUT": str(self.repo / "scope.txt")
                }), patch.object(sys, "argv", ["ci_scope.py", "--base", self.base, "--head", self.head]):
                    ci_scope.main()
                    result = (self.repo / "scope.txt").read_text()
                    self.assertIn("tools=true", result)
                    self.assertIn("windows=" + str(not receipt).lower(), result)
                    self.assertIn("macos=" + str(not receipt).lower(), result)
                    (self.repo / "scope.txt").unlink()

    def test_push_requires_the_registration_pr_receipt_or_its_proven_ancestor(self):
        with chdir(self.repo):
            for receipt, expected, fallback_calls in ((True, True, 0), ("skipped", True, 1), (False, False, 0)):
                with patch.object(ci_scope, "ancestor_native_jobs", return_value=receipt), \
                        patch.object(ci_scope, "native_receipt", return_value=True) as fallback:
                    self.assertEqual(ci_scope.registration_receipt("owner/repo", self.base, self.head,
                        {"windows", "macos"}, event="push"), expected)
                    self.assertEqual(fallback.call_count, fallback_calls)
            self.write("mac-app/Sources/Main.swift", "mixed")
            mixed = self.commit("not just registration")
            with patch.object(ci_scope, "ancestor_native_jobs") as query:
                self.assertFalse(ci_scope.registration_receipt("owner/repo", self.base, mixed,
                    {"windows", "macos"}, event="push"))
                query.assert_not_called()

    def test_receipt_requires_exact_tree_protected_run_and_both_native_jobs(self):
        parents = ["a"*40, "b"*40]
        merge = "c"*40
        tree = "d"*40
        run = {"id": 1, "head_sha": parents[1], "display_title": f"PR 90 {merge} code",
               "event": "pull_request", "status": "completed", "conclusion": "success",
               "updated_at": "2026-12-10T07:00:00Z", "run_attempt": 1}
        commit = {"sha": merge, "parents": [{"sha": p} for p in parents], "commit": {"tree": {"sha": tree}}}
        jobs = [{"name": n, "status": "completed", "conclusion": "success"}
                for n in ("changes", "tooling", "alignment-check", "windows", "macos")]
        def receipt(r=run, c=commit, j=jobs, age=1):
            instant = ci_scope.datetime.fromisoformat(run["updated_at"].replace("Z", "+00:00")).timestamp()
            with patch.object(ci_scope, "git", side_effect=[" ".join(parents), "Merge pull request #90 from owner/branch", tree]), \
                    patch.object(ci_scope, "actions_api", side_effect=[{"workflow_runs":[r]}, c, {"jobs":j}]), \
                    patch.object(ci_scope.time, "time", return_value=instant+age):
                return ci_scope.ancestor_native_jobs("owner/repo", self.base, {"macos", "windows"})
        self.assertIs(receipt(), True)
        self.assertFalse(receipt(r=dict(run, conclusion="failure")))
        self.assertFalse(receipt(r=dict(run, status="in_progress")))
        self.assertFalse(receipt(age=24*3600+1))
        self.assertFalse(receipt(c=dict(commit, commit={"tree":{"sha":"e"*40}})))
        self.assertFalse(receipt(c=dict(commit, parents=[{"sha":"e"*40}, {"sha":parents[1]}])))
        self.assertFalse(receipt(j=[j for j in jobs if j["name"] != "alignment-check"]))
        self.assertFalse(receipt(j=[dict(j, conclusion="failure") if j["name"]=="macos" else j for j in jobs]))
        self.assertEqual(receipt(j=[dict(j, conclusion="skipped") if j["name"]=="macos" else j for j in jobs]), "skipped")

    def test_only_protected_registration_chain_can_reach_earlier_receipt(self):
        with chdir(self.repo):
            with patch.object(ci_scope, "ancestor_native_jobs", side_effect=["skipped", True]):
                self.assertTrue(ci_scope.native_receipt("owner/repo", self.head, {"macos"}))
            with patch.object(ci_scope, "ancestor_native_jobs", side_effect=FileNotFoundError):
                self.assertFalse(ci_scope.native_receipt("owner/repo", self.head, {"macos"}))
            with patch.object(ci_scope, "ancestor_native_jobs", return_value=False) as query:
                self.assertFalse(ci_scope.native_receipt("owner/repo", self.head, {"macos"}))
                query.assert_called_once()
            self.write("mac-app/Sources/Main.swift", "mixed")
            mixed = self.commit("mixed")
            with patch.object(ci_scope, "ancestor_native_jobs", side_effect=["skipped", True]) as query:
                self.assertFalse(ci_scope.native_receipt("owner/repo", mixed, {"macos"}))
                query.assert_called_once()


class HomepageCloseoutTests(unittest.TestCase):
    BODY = """## 下载

- 下载信息不是功能

## 本次更新

### Windows 桥接 0.6.46

**优化**
- 设置布局
- More detail

**修复**
- 刷新状态

### 沿用组件（无需更新）
- 固件沿用

## English

### Windows bridge 0.6.46

**Improvements**
- Settings layout
- More detail

**Fixes**
- Status refresh

### Unchanged components
- Firmware retained

<!-- aibot-product-release:abc -->
"""

    def test_bilingual_closeout_only_replaces_managed_block_and_checks_staleness(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            catalog = {"downloads": {
                "windows":{"tag":"v1.0.55","version":"0.6.46"},
                "macos":{"tag":"v1.0.54","version":"0.6.45"},
                "tab5-upgrade":{"tag":"v1.0.54","version":"0.2.329-ui"},
                "esp8266":{"tag":"v1.0.53","version":"0.5.9"}
            }}
            (root / "download-catalog.json").write_text(json.dumps(catalog))
            originals = {}
            for name, heading in homepage_release.HEADINGS.items():
                originals[name] = "Media and original content\n\n" + heading + "\n\nOld history\n\n## Guide\n"
                (root/name).write_text(originals[name], encoding="utf-8")
            apply = lambda **kw: homepage_release.update(root, "owner/repo", "v1.0.55", self.BODY, **kw)
            with self.assertRaisesRegex(ValueError, "Stale homepage"):
                apply(check=True)
            apply()
            apply(check=True)
            homepage_release.check_catalog(root, catalog, "owner/repo")
            first = {name:(root/name).read_text() for name in originals}
            apply()
            self.assertEqual(first, {name:(root/name).read_text() for name in originals})
            for name, text in first.items():
                self.assertIn("Media and original content", text)
                self.assertIn("Old history\n\n## Guide", text)
                self.assertIn("Windows 0.6.46 · Mac 0.6.45 · TAB5 0.2.329-ui · ESP8266 0.5.9", text)
                self.assertIn("/releases/tag/v1.0.55", text)
                self.assertNotIn("aibot-product-release", text)
                self.assertNotIn("More detail", text)
            self.assertIn("优化**：设置布局", first["README.md"])
            self.assertIn("Fixes:** Status refresh", first["README.en.md"])
            self.assertNotIn("下载信息不是功能", first["README.md"])
            self.assertNotIn("固件沿用", first["README.md"])
            for bad_text in (first["README.en.md"].replace("0.6.46", "0.6.43"),
                             first["README.en.md"].replace(homepage_release.END, "")):
                (root/"README.en.md").write_text(bad_text)
                with self.assertRaises(ValueError): apply(check=True)
                with self.assertRaises(ValueError): homepage_release.check_catalog(root, catalog, "owner/repo")
            with self.assertRaisesRegex(ValueError, "older product"):
                homepage_release.update(root, "owner/repo", "v1.0.54", self.BODY)
            for name, text in originals.items():
                (root/name).write_text(text, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Stale homepage legacy"):
                homepage_release.check_catalog(root, catalog, "owner/repo")
            catalog["downloads"]["windows"]["tag"] = "v1.0.56"
            (root/"download-catalog.json").write_text(json.dumps(catalog))
            with self.assertRaisesRegex(ValueError, "Missing managed"):
                homepage_release.check_catalog(root, catalog, "owner/repo")

    def test_public_body_requires_exact_non_draft_stable_release(self):
        release = {"tagName":"v1.0.55", "isDraft":False, "isPrerelease":False, "body":self.BODY}
        for changes in ({}, {"tagName":"v1.0.54"}, {"isDraft":True}, {"isPrerelease":True}):
            with patch.object(homepage_release, "run_cli", return_value=SimpleNamespace(stdout=json.dumps(dict(release, **changes)))):
                if changes:
                    with self.assertRaises(ValueError): homepage_release.public_body("owner/repo", "v1.0.55")
                else:
                    self.assertEqual(homepage_release.public_body("owner/repo", "v1.0.55"), self.BODY)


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
