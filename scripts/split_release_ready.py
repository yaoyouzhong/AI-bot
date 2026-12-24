"""Read-only pre-confirmation check for split releases. Does not authorize publication."""
import argparse
import hashlib
from pathlib import Path
import re

from homepage_release import note_examples
from release_sync_audit import REPO, cli_metadata, pipeline, valid_product_tag
from release_fastpath import require


def check_gallery(manifest):
    names = {n for n in manifest if n.startswith(("AI-bot-gallery-painting-", "HD-Gallery-parts"))}
    if not names:
        return
    standard, = [n for n in names if re.fullmatch(r"AI-bot-gallery-painting-standard-\d{4}\.\d{2}\.\d{2}\.\d+\.zip", n)]
    hd = standard.replace("-standard-", "-hd-")
    index = "HD-Gallery-parts.json"
    side = standard + ".sha256"
    parts = [f"{hd}.part{i:03d}" for i in range(1, len(names)-2)]
    require(parts and names == {standard, side, index, *parts}, "Unexpected painting scope")
    sums = "".join(f"{manifest[n]['sha256']}  {n}\n" for n in (standard, index, *parts)).encode()
    require(manifest[side] == dict(bytes=len(sums), sha256=hashlib.sha256(sums).hexdigest()),
            "Gallery checksums must cover standard, HD manifest and all parts")


def verify(tag, target, draft_id, pr, run, manifest, title, body):
    require(valid_product_tag(tag) and title.startswith(tag + ' '), 'Unexpected product title')
    pipeline.sha(target)
    for lang in (0, 1):
        require(note_examples(body, lang), 'Missing release notes')
    release = cli_metadata(f'/releases/{draft_id}')
    require(release['id'] == draft_id and release['draft'] is True and not release['prerelease']
            and release['target_commitish'] == target and release['tag_name'] == tag,
            'Wrong draft or source')
    require(release['name'] == title and release['body'].replace('\r\n','\n').strip() == body.strip(),
            'Draft notes changed')
    for ref in (tag, 'main'):
        require(cli_metadata('/commits/' + ref)['sha'] == target, 'Unexpected tag or main')
    pull = cli_metadata(f'/pulls/{pr}')
    require(pull['merged'] and pull['merge_commit_sha'] == target and pull['base']['ref'] == 'main'
            and pull['head']['repo']['full_name'].lower() == REPO.lower(), 'Wrong release PR')
    head = pull['head']['sha']
    check = cli_metadata(f'/actions/runs/{run}')
    require(check['event'] == 'pull_request' and check['path'] == '.github/workflows/ci.yml'
            and check['head_sha'] == head and check['conclusion'] == 'success'
            and check['status'] == 'completed', 'Release CI not successful')
    jobs = cli_metadata(f'/actions/runs/{run}/jobs?per_page=100')
    require(len(jobs['jobs']) == jobs['total_count'] and any(
        j['name'] == 'alignment-check' and j['head_sha'] == head and j['conclusion'] == 'success'
        for j in jobs['jobs']), 'Missing alignment-check')
    require('SHA256SUMS.txt' in manifest, 'Missing product checksums')
    check_gallery(manifest)
    for name in manifest:
        pipeline.safe_name(name)
    missing = set(manifest) - {a['name'] for a in release['assets']}
    require(not missing, 'Still missing: ' + ', '.join(sorted(missing)))
    pipeline.verify_remote(release, manifest)
    require(all(a['state'] == 'uploaded' for a in release['assets']), 'Upload incomplete')
    prefix = f'https://github.com/{REPO}/releases/download/{tag}/'
    for name in re.findall(re.escape(prefix) + r'([^\s)]+)', body):
        require(name in manifest, 'Unbound download link: ' + name)
    print('SPLIT_DRAFT_CHECK_OK', tag, target, len(manifest))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    for key in ('tag','target'):
        p.add_argument(key)
    for key in ('draft-id','pr','run'):
        p.add_argument('--'+key, required=True, type=int)
    for key in ('manifest','title','body'):
        p.add_argument('--'+key, required=True, type=Path)
    args = p.parse_args()
    verify(args.tag, args.target, args.draft_id, args.pr, args.run, pipeline.read(args.manifest),
           args.title.read_text(encoding='utf8').strip(), args.body.read_text(encoding='utf8'))
