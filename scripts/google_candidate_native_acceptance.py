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


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


def digest(path):
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sha", required=True, help="Exact candidate commit (40 hexadecimal characters)")
    parser.add_argument("--output", required=True, type=Path, help="New local directory outside tracked source")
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
    if system == "Windows":
        project = ROOT / "windows-app/AIBotBridge/AIBotBridge.csproj"
        executable = project.parent / "bin/Release/net8.0-windows10.0.19041.0/AIBotBridge.dll"
        commands.append(("release-build", ["dotnet", "build", str(project), "-c", "Release", "--no-restore"]))
        for name, flag, path in [
            ("quota-fixtures", "--self-test-antigravity-quota", None),
            ("quota-native-ui", "--self-test-antigravity-quota-ui", output/"quota-ui"),
            ("acp-fixtures", "--self-test-antigravity-acp", None),
            ("acp-native-ui", "--self-test-antigravity-acp-ui", output/"acp-ui"),
            ("transport-fixtures", "--self-test-antigravity-transport", None),
            ("existing-provider-and-display-regression", "--self-test-public", None),
        ]:
            commands.append((name, ["dotnet", str(executable), flag] + ([str(path)] if path else [])))
    elif system == "Darwin":
        package = ROOT / "mac-app"
        executable = package / ".build/release/AIBotBridge"
        env["AIBOT_ANTIGRAVITY_UI_PREVIEW_DIR"] = str(output/"acp-ui")
        env["AIBOT_ANTIGRAVITY_QUOTA_UI_PREVIEW_DIR"] = str(output/"quota-ui")
        commands.extend([
            ("native-tests", ["swift", "test", "--package-path", str(package), "--disable-automatic-resolution"]),
            ("release-build", ["swift", "build", "-c", "release", "--package-path", str(package), "--disable-automatic-resolution"]),
            ("device-language-and-mirror-ui", [str(executable), "--self-test-device-language", str(output/"mirror-ui")]),
        ])
    else:
        parser.error("native Windows or macOS required; Linux cross-build is not native acceptance")
    if args.plan:
        print(json.dumps({"sha": args.sha, "platform":system, "commands":commands}, indent=2))
        return 0
    output.mkdir(parents=True)
    receipt = {"schemaVersion":1, "sourceSha":args.sha, "platform":system, "architecture":platform.machine(),
               "startedAt":datetime.now(timezone.utc).isoformat(), "mode":"synthetic_native",
               "checks":[], "artifacts":[], "realAccount":"pending", "hardware":"pending", "visualReview":"pending",
               "installation":"not_authorized", "release":"not_authorized"}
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
    # Never bind a pre-existing binary to this SHA on a failed build.
    for path in ([executable] if built else []) + list(output.rglob("*.png")):
        if path.is_file():
            receipt["artifacts"].append({"file":path.name,"bytes":path.stat().st_size,"sha256":digest(path)})
    if git("status", "--porcelain") or git("rev-parse", "HEAD") != args.sha:
        receipt["sourceChangedDuringTest"] = True; succeeded = False
    receipt["finishedAt"] = datetime.now(timezone.utc).isoformat()
    receipt["syntheticNativeStatus"] = "pass" if succeeded else "incomplete"
    save()
    return 0 if succeeded else 1


if __name__ == "__main__":
    sys.exit(main())
