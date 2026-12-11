"""Targeted synthetic native acceptance for the unreleased Google candidate.

No Google CLI, subscription, hardware write, installation, permission change or
release. Build dependencies must already be resolved. Each receipt binds the
clean source SHA to the actual native checks and generated artifacts.
"""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]
R2_MAC_TESTS = (
    "testFramesHandleFragmentedCoalescedAndEOF",
    "testLiveSyntheticPeerShortRepliesAndExplicitDisconnect",
    "testLiveSyntheticPeerReversePermissionRequestDisconnectsWithoutReply",
    "testLiveSyntheticPeerEOFDisconnectsAndReaps",
    "testLiveSyntheticPeerTimeoutTerminatesIncompleteFrame",
    "testBilingualFixtureQuotaWindow",
)
OVERVIEW_MAC_TEST = "testTAB5OverviewDataHintAndProjection"
SESSION_MAC_TESTS = (
    "testTAB5SessionPublicationConsentAndRevocation",
    "testTAB5SessionPublicationCachedWiFiRevocation",
    "testBilingualSyntheticWindowPreviews",
)


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


def digest(path):
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sha", required=True, help="Exact candidate commit (40 hexadecimal characters)")
    parser.add_argument("--output", required=True, type=Path, help="New local directory outside tracked source")
    parser.add_argument("--scope", choices=["full", "p143-r2", "p143-overview", "p143-session-status"], default="full",
                        help="p143-r2: prior layout/ACP fixes; p143-overview: desktop TAB5 overview guidance; p143-session-status: read-only connection status consent and UI")
    parser.add_argument("--plan", action="store_true", help="Print commands for this OS without running anything")
    args = parser.parse_args()
    if len(args.sha) != 40 or git("rev-parse", "HEAD") != args.sha:
        parser.error("checkout is not the exact candidate SHA")
    if git("status", "--porcelain"):
        parser.error("native validation requires a clean source checkout")
    system = platform.system()
    output = args.output.resolve()
    if output.exists():
        parser.error("use a new output directory to preserve previous evidence")
    commands = []
    env = dict(os.environ)
    targeted = args.scope == "p143-r2"
    overview = args.scope == "p143-overview"
    session_status = args.scope == "p143-session-status"
    if system == "Windows":
        project = ROOT / "windows-app/AIBotBridge/AIBotBridge.csproj"
        executable = project.parent / "bin/Release/net8.0-windows10.0.19041.0/AIBotBridge.dll"
        commands.append(("release-build", ["dotnet", "build", str(project), "-c", "Release", "--no-restore"]))
        for name, flag, path in [
            ("quota-fixtures", "--self-test-antigravity-quota", None),
            ("quota-native-ui", "--self-test-antigravity-quota-ui", output/"quota-ui"),
            ("acp-fixtures", "--self-test-antigravity-acp", None),
            ("acp-native-ui", "--self-test-antigravity-acp-ui", output/"acp-ui"),
            ("tab5-session-status-fixtures", "--self-test-antigravity-tab5-session", None),
            ("transport-fixtures", "--self-test-antigravity-transport", None),
            ("existing-provider-and-display-regression", "--self-test-public", None),
            ("tab5-overview-native-ui", "--self-test-antigravity-overview-ui", output/"overview-ui"),
        ]:
            if session_status and name not in {"tab5-session-status-fixtures", "acp-native-ui"}:
                continue
            if overview and name != "tab5-overview-native-ui":
                continue
            if targeted and name not in {"quota-native-ui", "acp-native-ui"}:
                continue
            commands.append((name, ["dotnet", str(executable), flag] + ([str(path)] if path else [])))
    elif system == "Darwin":
        package = ROOT / "mac-app"
        executable = package / ".build/release/AIBotBridge"
        if not targeted and not overview:
            env["AIBOT_ANTIGRAVITY_UI_PREVIEW_DIR"] = str(output/"acp-ui")
        env["AIBOT_ANTIGRAVITY_QUOTA_UI_PREVIEW_DIR"] = str(output/("overview-ui" if overview else "quota-ui"))
        tests = ["swift", "test", "--package-path", str(package), "--disable-automatic-resolution"]
        if targeted:
            tests += ["--filter", "MacAntigravityAcpTests[/.](" + "|".join(R2_MAC_TESTS[:-1]) +
                      ")|MacAntigravityQuotaTests[/.]" + R2_MAC_TESTS[-1]]
        if overview:
            tests += ["--filter", "MacAntigravityQuotaTests[/.]" + OVERVIEW_MAC_TEST]
        if session_status:
            tests += ["--filter", "MacAntigravityAcpTests[/.](" + "|".join(SESSION_MAC_TESTS) + ")"]
        commands.extend([
            ("session-status-native-tests" if session_status else "overview-native-test" if overview else "targeted-native-tests" if targeted else "native-tests", tests),
            ("release-build", ["swift", "build", "-c", "release", "--package-path", str(package), "--disable-automatic-resolution"]),
        ])
        if not targeted and not overview and not session_status:
            commands.append(("device-language-and-mirror-ui", [str(executable), "--self-test-device-language", str(output/"mirror-ui")]))
    else:
        parser.error("native Windows or macOS required; Linux cross-build is not native acceptance")
    if args.plan:
        print(json.dumps({"sha": args.sha, "platform":system, "commands":commands}, indent=2))
        return 0
    output.mkdir(parents=True)
    receipt = {"schemaVersion":1, "sourceSha":args.sha, "platform":system, "architecture":platform.machine(),
               "startedAt":datetime.now(timezone.utc).isoformat(), "mode":"synthetic_native",
               "scope":args.scope,
               "checks":[], "artifacts":[], "realAccount":"pending", "hardware":"pending", "visualReview":"pending",
               "installation":"not_authorized", "release":"not_authorized"}
    if targeted:
        receipt["previousSourceSha"] = "7d33faa27a96b0c896c1d3eacd7fb6e4858c92a0"
        receipt["scopeNote"] = "Only changed native paths; prior receipts for unaffected functions remain separate. Visual inspection remains pending even when captures pass."
    if overview:
        receipt["previousSourceSha"] = "cfe1e05b12b2d404b9bc6d0e337025e5a3cf313b"
        receipt["scopeNote"] = "Only host TAB5 overview guidance and unchanged settings/data projection checks. Device rendering is separately verified; visual review remains pending."
    if session_status:
        receipt["previousSourceSha"] = "f1e91b00ca89ae82e43e2de5c5d43551a7ad79ea"
        receipt["scopeNote"] = "Only affected session status consent, projection, revoke and current ACP window. No real CLI or device access. Separate private device brand preview is not a public build."
    def save():
        (output/"native-receipt.json").write_text(json.dumps(receipt, ensure_ascii=False, indent=2)+"\n",encoding="utf-8")
    save()
    succeeded = True
    for index, (name, command) in enumerate(commands):
        log = output/(name+".log")
        start = time.monotonic()
        code = None
        try:
            with log.open("wb") as file:
                code = subprocess.run(command, cwd=ROOT, env=env, stdout=file, stderr=subprocess.STDOUT, timeout=1800, check=False).returncode
            status = "pass" if code == 0 else "fail"
            if name == "targeted-native-tests" and status == "pass":
                # A typo in a SwiftPM --filter can select zero tests and still
                # exit successfully. Require every intended named test in the log.
                transcript = log.read_text(encoding="utf-8", errors="replace")
                if any(test not in transcript for test in R2_MAC_TESTS):
                    status = "fail"
            if name == "overview-native-test" and status == "pass" and OVERVIEW_MAC_TEST not in log.read_text(encoding="utf-8", errors="replace"):
                status = "fail"
            if name == "session-status-native-tests" and status == "pass":
                transcript = log.read_text(encoding="utf-8", errors="replace")
                if any(test not in transcript for test in SESSION_MAC_TESTS):
                    status = "fail"
        except (OSError, subprocess.TimeoutExpired) as exc:
            status = "blocked"; log.write_text(type(exc).__name__+"\n",encoding="utf-8")
        receipt["checks"].append({"id":name,"status":status,"exitCode":code,"durationSeconds":round(time.monotonic()-start,2),"log":log.name,"logSha256":digest(log)})
        succeeded &= status == "pass"
        print(name, status, flush=True)
        save()
        if name == "existing-provider-and-display-regression" and status == "pass":
            image=ROOT/"artifacts/antigravity-mirror-self-test.png"
            if image.is_file():
                (output/"mirror-ui").mkdir(exist_ok=True)
                shutil.copy2(image, output/"mirror-ui"/image.name)
            else:
                receipt["checks"].append({"id":"mirror-native-ui","status":"fail","reason":"Fixture image missing"}); succeeded=False
        if name == "release-build" and status != "pass":
            for remaining,_ in commands[index+1:]:
                receipt["checks"].append({"id":remaining,"status":"blocked","reason":"Build failed; stale binaries not used"})
            break
    built = any(check["id"] == "release-build" and check["status"] == "pass" for check in receipt["checks"])
    if targeted:
        expected = [(output/"quota-ui", 6, "antigravity-quota-geometry.json"),
                    (output/"acp-ui", 12, "antigravity-session-geometry.json")] if system == "Windows" else [
                    (output/"quota-ui", 4, "antigravity-quota-layout.json")]
        for directory, image_count, geometry in expected:
            images = list(directory.glob("*.png"))
            complete = len(images) == image_count and (directory/geometry).is_file()
            receipt["checks"].append({"id":f"{directory.name}-capture-inventory", "status":"pass" if complete else "fail",
                                      "expectedImages":image_count, "actualImages":len(images), "geometryPresent":(directory/geometry).is_file()})
            succeeded &= complete
    if overview:
        directory = output/"overview-ui"
        geometry = "tab5-overview-hint-geometry.json" if system == "Windows" else "antigravity-tab5-overview-layout.json"
        images = list(directory.glob("*.png"))
        complete = len(images) == 4 and (directory/geometry).is_file()
        receipt["checks"].append({"id":"overview-ui-capture-inventory","status":"pass" if complete else "fail",
                                  "expectedImages":4,"actualImages":len(images),"geometryPresent":(directory/geometry).is_file()})
        succeeded &= complete
    if session_status:
        directory = output/"acp-ui"
        geometry = "antigravity-session-geometry.json" if system == "Windows" else "antigravity-session-layout.json"
        images = list(directory.glob("*.png"))
        complete = len(images) == 12 and (directory/geometry).is_file()
        receipt["checks"].append({"id":"session-status-ui-capture-inventory","status":"pass" if complete else "fail",
                                  "expectedImages":12,"actualImages":len(images),"geometryPresent":(directory/geometry).is_file()})
        succeeded &= complete
    # Never bind a pre-existing binary to this SHA on a failed build.
    rendered = list(output.rglob("*.png")) + [p for p in output.rglob("*.json") if p.name != "native-receipt.json"]
    for path in ([executable] if built else []) + rendered:
        if path.is_file():
            filename = path.relative_to(output).as_posix() if path.is_relative_to(output) else path.name
            receipt["artifacts"].append({"file":filename,"bytes":path.stat().st_size,"sha256":digest(path)})
    if git("status", "--porcelain") or git("rev-parse", "HEAD") != args.sha:
        receipt["sourceChangedDuringTest"] = True; succeeded = False
    receipt["finishedAt"] = datetime.now(timezone.utc).isoformat()
    receipt["syntheticNativeStatus"] = "pass" if succeeded else "incomplete"
    save()
    return 0 if succeeded else 1


if __name__ == "__main__":
    sys.exit(main())
