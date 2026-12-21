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


def check_source(tag, target, main):
    client = mirror.Client(False)
    def compare(ref, expected):
        fast.require(read_json("/commits/" + ref)["sha"] == expected, "GitHub moved: " + ref)
        fast.require((client.commit(ref) or {}).get("sha") == expected, "Gitee differs: " + ref)
    with ThreadPoolExecutor(max_workers=2) as pool:
        tagged = pool.submit(compare, tag, target)
        compare("main", main)
        tagged.result()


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
    dc.verify_gitee_mirror(catalog)
    with ThreadPoolExecutor(max_workers=3) as pool:
        jobs = {pool.submit(mirror.verify_attachment, tag, a, expected[a["name"]]): a["name"]
                for a in files if a["name"] in expected}
        for job in as_completed(jobs):
            job.result()
            print("verified", jobs[job], file=sys.stderr, flush=True)


def audit(tag, target, main, manifest, confirmed_at):
    start = fast.parse_time(confirmed_at)
    fast.require(valid_product_tag(tag), "Expected product tag")
    pipeline.sha(target)
    pipeline.sha(main)
    latest = read_json("/releases/latest")
    fast.require(latest["tag_name"] == tag and not latest["draft"] and not latest["prerelease"],
                 "GitHub Latest differs")
    pipeline.verify_remote(latest, manifest)
    fast.require(all(a["state"] == "uploaded" for a in latest["assets"]), "Incomplete upload")
    published = fast.parse_time(latest["published_at"])
    fast.require(published >= start, "Confirmation postdates publication")
    catalog = dc.load()
    fast.require(latest_tag(catalog) == tag, "Use the matching closeout catalog")
    with ThreadPoolExecutor(max_workers=5) as pool:
        jobs = [pool.submit(fast.verify_public, REPO, tag, manifest),
                pool.submit(dc.verify_online, catalog),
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
    check_source(tag, target, main)
    finished = fast.utc_now()
    seconds = (fast.parse_time(finished)-start).total_seconds()
    return {"tag":tag, "confirmedAt":confirmed_at, "githubPublishedSeconds":(published-start).total_seconds(),
            "verifiedAt":finished, "confirmationToAuditSeconds":seconds, "limitSeconds":600,
            "status":"complete" if seconds<=600 else "overdue", "visualAcceptance":"separate"}


def worker(args):
    report = audit(args.tag, args.target, args.main, pipeline.read(args.manifest), args.confirmed_at)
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
