"""Prepare only approved annual painting files. No release creation or publication."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import zipfile

from download_catalog import hd_archive
from upload_release_resumable import digest, upload


def prepare(annual, version, standard_sha, hd_sha, manifest_sha, output):
    if not re.fullmatch(r'\d{4}\.\d{2}\.\d{2}\.\d+', version):
        raise ValueError('Invalid painting version')
    standard = annual / f'AI-bot-gallery-painting-standard-{version}.zip'
    hd = f'AI-bot-gallery-painting-hd-{version}.zip'
    index = annual / 'parts' / 'HD-Gallery-parts.json'
    if digest(index) != manifest_sha or digest(standard) != standard_sha:
        raise ValueError('Approved source digest mismatch')
    with zipfile.ZipFile(standard) as z:
        meta = json.loads(z.read('PACK.json'))
        ids = [w['id'] for w in json.loads(z.read('catalog.json'))]
        if (meta['version'] != version or meta['collection'] != 'annual'
                or meta['works'] != 366 or len(ids) != 366 or len(set(ids)) != 366):
            raise ValueError('Expected the approved annual 366 collection')
    data = json.loads(index.read_bytes())
    archive, = data['archives']
    if set(data) != {'schema', 'chunkBytes', 'archives'} or set(archive) != {'name','bytes','sha256','parts'}:
        raise ValueError('Unexpected metadata')
    hd_archive(dict(file=hd, size=archive['bytes'], sha256=hd_sha, parts=len(archive['parts'])), data)
    files = {standard.name: standard, index.name: index}
    hashes = {standard.name: standard_sha, index.name: manifest_sha}
    joined = hashlib.sha256()
    for i, part in enumerate(archive['parts'], 1):
        name = part['name']
        path = index.parent / name
        if (set(part) != {'name','bytes','sha256'} or name != f'{hd}.part{i:03d}'
                or path.stat().st_size != part['bytes']):
            raise ValueError('Unexpected part')
        sha = hashlib.sha256()
        with path.open('rb') as stream:
            while chunk := stream.read(1024 * 1024):
                joined.update(chunk)
                sha.update(chunk)
        if sha.hexdigest() != part['sha256']:
            raise ValueError('Part digest mismatch: ' + name)
        files[name], hashes[name] = path, part['sha256']
    if joined.hexdigest() != hd_sha:
        raise ValueError('Reassembled HD digest mismatch')
    output.mkdir(parents=True, exist_ok=True)
    sidecar = output / (standard.name + '.sha256')
    content = ''.join(f'{sha}  {name}\n' for name, sha in hashes.items()).encode()
    if not sidecar.exists():
        with sidecar.open('xb') as stream:
            stream.write(content)
    if sidecar.read_bytes() != content:
        raise ValueError('Existing gallery checksums differ; use a fresh output directory')
    files[sidecar.name], hashes[sidecar.name] = sidecar, hashlib.sha256(content).hexdigest()
    return files, {k: dict(bytes=v.stat().st_size, sha256=hashes[k]) for k,v in files.items()}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('annual', type=Path)
    p.add_argument('version')
    for field in ('standard', 'hd', 'manifest'):
        p.add_argument('--'+field+'-sha', required=True)
    p.add_argument('--output', type=Path, required=True)
    p.add_argument('--draft-id', type=int)
    p.add_argument('--tag')
    p.add_argument('--target')
    p.add_argument('--execute', action='store_true')
    a = p.parse_args()
    files, manifest = prepare(a.annual, a.version, a.standard_sha, a.hd_sha, a.manifest_sha, a.output)
    print(json.dumps(manifest, indent=2))
    if a.execute:
        if not (a.draft_id and a.draft_id > 0 and re.fullmatch(r'v\d+\.\d+\.\d+', a.tag or '')
                and re.fullmatch('[0-9a-f]{40}', a.target or '')):
            p.error('An approved draft ID, product tag and commit are required')
        upload('yaoyouzhong/AI-bot', a.tag, a.annual, manifest, a.output/'painting-state.json',
               require_draft=True, pinned=(a.draft_id,a.target), paths=files)


if __name__ == '__main__':
    main()
