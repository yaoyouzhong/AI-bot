"""Read-only end-to-end audit for split publishers including external TAB5 builds.

Run against an independently frozen public GitHub asset manifest and the actual
confirmation timestamp. This verifier has no publishing or authorization role.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import json
import multiprocessing
from pathlib import Path
import sys

from github_cli import run_cli
import download_catalog as dc
import gitee_release_mirror as mirror
import release_fastpath as fast
import release_pipeline as pipeline
from homepage_release import latest_tag
from product_release import valid_product_tag

REPO = "yaoyouzhong/AI-bot"


def read_json(path):
    with dc.request(dc.API + path) as response:
        return json.load(response)


def cli_metadata(path):
    # No credentials on redirects to asset hosts. Only trusted repository metadata.
    return json.loads(run_cli(["api", "repos/" + REPO + path], timeout=30).stdout)


def stable_index():
    result = []
    for page in range(1, 101):
        batch = cli_metadata(f"/releases?per_page=100&page={page}")
        result.extend(x for x in batch if not x["draft"] and not x["prerelease"])
        if len(batch) < 100:
            return result
    raise ValueError("Release pagination limit reached")


def check_source(tag, target, main, metadata=None):
    metadata = metadata or read_json
    client = mirror.Client(False)
    def compare(ref, expected):
        fast.require(metadata("/commits/" + ref)["sha"] == expected, "GitHub moved: " + ref)
        fast.require((client.commit(ref) or {}).get("sha") == expected, "Gitee differs: " + ref)
    with ThreadPoolExecutor(max_workers=2) as pool:
        tagged = pool.submit(compare, tag, target)
        compare("main", main)
        tagged.result()


def verify_download(tag, asset, expected):
    try:
        mirror.verify_attachment(tag, asset, expected)
    except (TimeoutError, mirror.ShortDownload) as error:
        # Retry only the interrupted public GET once, within the same audit deadline.
        print("retry", type(error).__name__, asset["name"], file=sys.stderr, flush=True)
        mirror.verify_attachment(tag, asset, expected)


def check_mirror(tag, target, catalog, title, body):
    client = mirror.Client(False)
    release = client.latest()
    fast.require(release and release["tag_name"] == tag and release["prerelease"] is False
                 and release["target_commitish"] == target, "Not the expected stable mirror")
    marker = "<!-- aibot-gitee-mirror:" + mirror.release_identity(tag, target, catalog) + " -->"
    fast.require(release["name"] == title and release["body"].strip() == body.rstrip() + "\n\n" + marker,
                 "Mirror release notes differ")
    expected = mirror.expected_assets(catalog)
    files = client.attachments(release["id"])
    fast.require(len(files) == len(expected)+1 and
                 {a["name"] for a in files} == set(expected) | {"SHA256SUMS.txt"},
                 "Missing, unexpected or duplicate mirror attachment")
    with ThreadPoolExecutor(max_workers=4) as pool:
        jobs = {pool.submit(verify_download, tag, a, expected[a["name"]]): a["name"]
                for a in sorted(files, key=lambda item: item.get("size", 0), reverse=True)
                if a["name"] in expected}
        jobs[pool.submit(dc.verify_gitee_mirror, catalog)] = "mirror inventory and checksums"
        for job in as_completed(jobs):
            job.result()
            print("verified", jobs[job], file=sys.stderr, flush=True)


def audit(tag, target, main, manifest, confirmed_at, *, cli=False):
    start = fast.parse_time(confirmed_at)
    fast.require(valid_product_tag(tag), "Expected product tag")
    pipeline.sha(target)
    pipeline.sha(main)
    metadata = cli_metadata if cli else read_json
    latest = metadata("/releases/latest")
    fast.require(latest["tag_name"] == tag and not latest["draft"] and not latest["prerelease"],
                 "GitHub Latest differs")
    pipeline.verify_remote(latest, manifest)
    fast.require(all(a["state"] == "uploaded" for a in latest["assets"]), "Incomplete upload")
    published = fast.parse_time(latest["published_at"])
    fast.require(published >= start, "Confirmation postdates publication")
    catalog = dc.load()
    fast.require(latest_tag(catalog) == tag, "Use the matching closeout catalog")
    with ThreadPoolExecutor(max_workers=5) as pool:
        jobs = [pool.submit(fast.verify_public, REPO, tag, manifest, cli_latest=latest if cli else None),
                pool.submit(lambda: dc.verify_online(catalog, releases=stable_index()) if cli else dc.verify_online(catalog)),
                pool.submit(fast.verify_sites, catalog, REPO, dc.request),
                pool.submit(check_mirror, tag, target, catalog, latest["name"], latest["body"])]
        names = dict(zip(jobs, ("github", "catalog", "documents", "gitee")))
        for job in as_completed(jobs):
            try:
                job.result()
            except Exception as error:
                print(names[job], type(error).__name__, file=sys.stderr, flush=True)
                raise
            print("verified", names[job], file=sys.stderr, flush=True)
    check_source(tag, target, main, metadata)
    finished = fast.utc_now()
    seconds = (fast.parse_time(finished)-start).total_seconds()
    return {"tag":tag, "confirmedAt":confirmed_at, "githubPublishedSeconds":(published-start).total_seconds(),
            "verifiedAt":finished, "confirmationToAuditSeconds":seconds, "limitSeconds":600,
            "status":"complete" if seconds<=600 else "overdue", "visualAcceptance":"separate"}


def worker(args):
    report = audit(args.tag, args.target, args.main, pipeline.read(args.manifest), args.confirmed_at, cli=args.github_cli)
    print(json.dumps(report, indent=2), flush=True)
    sys.exit(0 if report["status"] == "complete" else 2)


def audit_limit(confirmed_at):
    elapsed = (fast.parse_time(fast.utc_now()) - fast.parse_time(confirmed_at)).total_seconds()
    # Late forensic rechecks have their own bound and cannot turn a miss into a pass.
    return min(180, 600 - elapsed) if elapsed < 600 else 180


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("target")
    parser.add_argument("main")
    parser.add_argument("manifest", type=Path)
    parser.add_argument("--confirmed-at", required=True)
    parser.add_argument("--github-cli", action="store_true",
                        help="Use gh for GitHub metadata. Actual downloads and public Latest stay anonymous.")
    args = parser.parse_args()
    limit = audit_limit(args.confirmed_at)
    child = multiprocessing.get_context("spawn").Process(target=worker, args=(args,))
    child.start()
    child.join(limit)
    if child.is_alive():
        # Only our read-only verifier. Never stop the publisher or an upload.
        child.terminate()
        child.join()
        sys.exit("Public audit timed out. Missing checks remain unverified.")
    sys.exit(child.exitcode)
