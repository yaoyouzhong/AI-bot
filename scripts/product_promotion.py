"""Publish accepted components through one independently numbered product release."""
from __future__ import annotations

import hashlib
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

import release_pipeline as pipeline
from artifact_names import ESP_FLASH_TEMPLATE, UPDATE_ALIASES, names
from product_release import (PRODUCT_ONLY_MARKER, historical_product_title, next_product_version,
                             plan_identity, render_product, valid_product_tag, valid_product_title)

LABELS = {'windows': 'Windows 安装器', 'macos': 'Mac 应用', 'esp8266': 'ESP8266 固件',
          'tab5-first': 'TAB5 首次安装', 'tab5-upgrade': 'TAB5 升级'}


FIVE = 'canonical-five-v1'


def compact_names(candidate):
    version = candidate['version']
    if candidate['component'] == 'esp8266':
        flash = ESP_FLASH_TEMPLATE.format(version=version)
        return [flash, flash + '.sha256']
    keys = {'bridge': ('windows', 'macos'), 'tab5': ('tab5-first', 'tab5-upgrade')}
    return [names(key, version)[0] for key in keys[candidate['component']]]


def compact_scope(components):
    if not any(item.get('profile') for item in components):
        return False
    if (sorted(item['candidate']['component'] for item in components) != ['bridge', 'esp8266', 'tab5']
            or any(item.get('profile') != FIVE or item['pending'] for item in components)):
        raise ValueError('Compact release requires three fully accepted components')
    for item in components:
        required = compact_names(item['candidate'])
        if (item['sources'] != {n: n for n in required}
                or [d['name'] for d in item['downloads']] != [n for n in required if not n.endswith('.sha256')]):
            raise ValueError('Compact asset scope mismatch')
    return True


def component_plan(entry):
    directory = Path(entry['directory'])
    candidate, acceptance, pending = pipeline.readiness(directory, entry['acceptance'], expected_source=entry.get('expected_source'))
    allowed = entry.get('allow_deferred') and all(acceptance['checks'].get(c, {}).get('result') == 'deferred' and acceptance['checks'][c].get('reason', '').strip() for c in pending)
    if pending and not allowed:
        raise ValueError('Pending or failed acceptance: ' + ', '.join(pending))
    if candidate['component'] == 'bridge':
        candidate = {**candidate, 'tag': 'bridge-v' + candidate['version']}
    build = pipeline.read(directory / 'BUILD.json')
    bridge = bool(entry.get('minimal_bridge_assets'))
    tab5 = bool(entry.get('minimal_tab5_assets'))
    available = pipeline.publication_assets(candidate, build, minimal_bridge_assets=bridge, minimal_tab5_assets=tab5)
    downloads, sources = [], {}
    for key in ('windows', 'macos', 'esp8266', 'tab5-first', 'tab5-upgrade'):
        filenames = names(key, candidate['version'])
        name = filenames[0]
        if name in available:
            downloads.append({'name': name, 'label': LABELS[key]})
            for filename in filenames if key in UPDATE_ALIASES else (name,):
                sources[filename] = available[filename]
    if candidate['component'] == 'esp8266':
        flash = ESP_FLASH_TEMPLATE.format(version=candidate['version'])
        if flash in available:
            downloads.insert(0, {'name': flash, 'label': 'ESP8266 精简刷机包'})
            sources.update({flash: available[flash], flash + '.sha256': available[flash + '.sha256']})
    if build.get('tab5Source') and not tab5:
        source = build['tab5Source']['file']
        downloads.append({'name': source, 'label': 'TAB5 对应源码'})
        sources[source] = available[source]
    profile = entry.get('profile')
    if profile:
        if profile != FIVE or pending:
            raise ValueError('Invalid or pending compact release')
        required = compact_names(candidate)
        if any(sources.get(n) != n for n in required):
            raise ValueError('Missing canonical compact asset')
        sources = {n: n for n in required}
        downloads = [d for d in downloads if d['name'] in sources]
    return {'candidate': candidate, 'profile': profile, 'downloads': downloads, 'acceptance': acceptance, 'pending': pending,
            'notes': (directory / 'RELEASE-NOTES.md').read_text(encoding='utf-8-sig'),
            'directory': directory, 'sources': sources,
            'minimal_bridge_assets': bridge, 'minimal_tab5_assets': tab5}


def public_releases(repository):
    result = []
    for page in range(1, 11):
        rows = pipeline.gh_json(['api', f'repos/{repository}/releases?per_page=100&page={page}'])
        if not isinstance(rows, list): raise ValueError('Invalid GitHub release list')
        result.extend(rows)
        if len(rows) < 100: return result
    raise ValueError('Too many releases to allocate a product version safely')


def product_tags():
    lines = pipeline.git('ls-remote', '--tags', 'origin', 'refs/tags/v*').splitlines()
    return sorted({line.split('\t', 1)[1].removeprefix('refs/tags/') for line in lines
                   if '\trefs/tags/v' in line and not line.endswith('^{}')})


def matching_product(releases, identity):
    marker = '<!-- aibot-product-release:' + identity + ' -->'
    matches = [r for r in releases if marker in (r.get('body') or '')]
    if len(matches) > 1: raise ValueError('The same component set has multiple product releases')
    return matches[0] if matches else None


def ensure_product_tag(repository, tag, identity):
    remote = pipeline.git('remote', 'get-url', 'origin').removesuffix('.git')
    if remote not in (f'https://github.com/{repository}', f'git@github.com:{repository}'):
        raise ValueError('Git remote and requested repository disagree')
    source = pipeline.sha(pipeline.git('rev-parse', 'HEAD'))
    remote_main = pipeline.git('ls-remote', 'origin', 'refs/heads/main').splitlines()
    if len(remote_main) != 1 or remote_main[0].split()[0] != source:
        raise ValueError('Product tag must use the exact published main commit')
    workflow = pipeline.git('show', source + ':.github/workflows/release.yml')
    if '# aibot-product-version-tags: 1' not in workflow:
        raise ValueError('Product tag source predates product-only tag validation')
    existing = pipeline.git('ls-remote', 'origin', 'refs/tags/' + tag, 'refs/tags/' + tag + '^{}')
    if existing:
        raise ValueError('Product tag already exists without a matching release; inspect its reservation')
    if pipeline.git('tag', '--list', tag):
        if (pipeline.git('cat-file', '-t', 'refs/tags/' + tag) != 'tag'
                or pipeline.git('rev-parse', tag + '^{}') != source
                or pipeline.git('for-each-ref', '--format=%(contents)', 'refs/tags/' + tag) != 'AI-bot product release ' + identity):
            raise ValueError('Local product tag differs from the accepted reservation')
    else:
        subprocess.run(['git', 'tag', '-a', tag, source, '-m', 'AI-bot product release ' + identity], cwd=pipeline.ROOT, check=True)
    subprocess.run(['git', 'push', 'origin', 'refs/tags/' + tag], cwd=pipeline.ROOT, check=True)


def orphan_matches(repository, tag, identity, *, expected_source=None):
    """Recognize our own annotated tag if release creation was interrupted."""
    ref = pipeline.gh_json(['api', f'repos/{repository}/git/ref/tags/{tag}'])
    obj = ref.get('object', {})
    if obj.get('type') != 'tag': return False
    annotation = pipeline.gh_json(['api', f"repos/{repository}/git/tags/{obj['sha']}"])
    return (annotation.get('message', '').strip() == 'AI-bot product release ' + identity
            and annotation.get('object', {}).get('type') == 'commit'
            and (expected_source is None or annotation['object'].get('sha') == expected_source))


def verify_product_release(release, product):
    title = release['name']
    legacy_title = historical_product_title(product['tag'])
    legacy_title_matches = not release['draft'] and legacy_title is not None and (
        title == legacy_title or (
            product['tag'] in {f'v0.6.{n}' for n in range(21, 36)}
            and valid_product_title(title, legacy_title.removeprefix('AI-bot '))
        )
    )
    if (release['tag_name'] != product['tag'] or (not valid_product_title(title, product['tag']) and not legacy_title_matches)
            or '<!-- aibot-product-release:' + product['identity'] + ' -->' not in (release.get('body') or '')
            or release['draft'] and (release.get('body') or '').replace('\r\n', '\n') != product['body']
            or release.get('prerelease')):
        raise ValueError('Existing product release differs from accepted component scope')


def reserve_product(repository, components, manifest, *, expected_tag=None, expected_source=None):
    identity = plan_identity(components)
    releases = public_releases(repository)
    def matches(tag):
        return orphan_matches(repository, tag, identity, expected_source=expected_source) if expected_source else orphan_matches(repository, tag, identity)
    matching = matching_product(releases, identity)
    if matching:
        tag = matching['tag_name']
        if expected_tag is not None and tag != expected_tag:
            raise ValueError('Existing product tag differs from frozen product version')
        if not valid_product_tag(tag): raise ValueError('Matching product release has an invalid tag')
        number = tuple(map(int, tag[1:].split('.')))
        if matching['draft'] and any(not r.get('draft') and not r.get('prerelease') and valid_product_tag(r.get('tag_name', '')) and tuple(map(int, r['tag_name'][1:].split('.'))) > number for r in releases):
            raise ValueError('A newer product release is already public; do not publish this older draft as Latest')
        if not matches(tag):
            raise ValueError('Product release tag does not match its accepted component reservation')
        product = render_product(repository, tag[1:], components)
        verify_product_release(matching, product)
        if matching['draft'] and {a['name'] for a in matching['assets']} - set(manifest):
            raise ValueError('Product draft contains assets outside the accepted scope')
        return product, matching
    tags = product_tags()
    outstanding = [r for r in releases if r.get('draft') and valid_product_tag(r.get('tag_name', ''))
                   and '<!-- aibot-product-release:' in (r.get('body') or '')]
    if outstanding:
        raise ValueError('Another product release draft is already reserved; finish or resolve it first')
    version = next_product_version(tags)
    # No accepted product may be silently renumbered after a tag-only partial failure.
    release_tags = {r.get('tag_name') for r in releases}
    stable_tags = [tag for tag in tags if valid_product_tag(tag)]
    if stable_tags:
        highest = max(stable_tags, key=lambda tag: tuple(map(int, tag[1:].split('.'))))
        if highest not in release_tags:
            if not matches(highest):
                raise ValueError('Latest product tag has no release; inspect the existing reservation before retrying')
            version = highest[1:]
    if expected_tag is not None and 'v'+version != expected_tag:
        raise ValueError('Next product version changed; do not silently renumber the frozen candidate')
    product = render_product(repository, version, components)
    if product['tag'] in release_tags:
        raise ValueError('An unrelated release already reserves the next product version')
    if product['tag'] not in tags:
        ensure_product_tag(repository, product['tag'], identity)
    with tempfile.TemporaryDirectory(prefix='aibot-product-release-') as directory:
        notes = Path(directory) / 'notes.md'
        notes.write_text(product['body'], encoding='utf-8', newline='\n')
        pipeline.run_cli(['release', 'create', product['tag'], '--repo', repository, '--verify-tag', '--draft', '--latest=false', '--title', product['title'], '--notes-file', str(notes)], timeout=120)
    release = pipeline.remote_identity(repository, product['tag'])
    verify_product_release(release, product)
    if not matches(product['tag']):
        raise ValueError('Product tag does not match its accepted component reservation')
    if not release['draft']: raise ValueError('New product release must initially be a draft')
    return product, release


def stage_product(components, output):
    """Copy only accepted install/update packages and create a product checksum list."""
    output = Path(output)
    output.mkdir(parents=True, exist_ok=True)
    compact = compact_scope(components)
    selected = {}
    for item in components:
        candidate = item['candidate']
        for name, source_name in item['sources'].items():
            pipeline.safe_name(name)
            source = item['directory'] / source_name
            expected = candidate['files'][source_name]
            if name in selected or pipeline.file_record(source) != expected:
                raise ValueError('Product package duplicates or differs from accepted bytes: ' + name)
            selected[name] = (source, expected)
    if compact:
        sidecar = next(n for n in selected if n.endswith('.sha256'))
        package = sidecar.removesuffix('.sha256')
        if selected[sidecar][0].read_text(encoding='ascii') != f"{selected[package][1]['sha256']}  {package}\n":
            raise ValueError('ESP checksum does not match compact package')
        if any(p.is_symlink() for p in output.iterdir()):
            raise ValueError('Unexpected link in compact payload')
    if not selected: raise ValueError('Product release has no accepted install or update packages')
    if {p.name for p in output.iterdir()} - (set(selected) | {'SHA256SUMS.txt'}):
        raise ValueError('Unexpected product publication payload')
    for name, (source, expected) in selected.items():
        target = output / name
        if target.exists() and pipeline.file_record(target) != expected:
            raise ValueError('Existing product payload differs: ' + name)
        if not target.exists(): shutil.copyfile(source, target)
        if pipeline.file_record(target) != expected: raise ValueError('Copied product package differs: ' + name)
    sums = ''.join(f"{expected['sha256']}  {name}\n" for name, (_, expected) in sorted(selected.items()))
    checksum = output / 'SHA256SUMS.txt'
    if checksum.exists() and checksum.read_text(encoding='ascii').replace('\r\n', '\n') != sums:
        raise ValueError('Existing product checksum list differs')
    if not checksum.exists(): checksum.write_text(sums, encoding='ascii', newline='\n')
    return {p.name: pipeline.file_record(p) for p in output.iterdir()}


def historical_manifest(components, manifest):
    """Verify already-published product pages from the old, smaller asset layout."""
    filenames = {
        names(key, item['candidate']['version'])[0]
        for item in components
        for key in LABELS
    }
    expected = {name: record for name, record in manifest.items() if name in filenames}
    sums = ''.join(f"{record['sha256']}  {name}\n" for name, record in sorted(expected.items())).encode('ascii')
    return {**expected, 'SHA256SUMS.txt': {'bytes': len(sums), 'sha256': hashlib.sha256(sums).hexdigest()}}


def promote_product(entries, repository, *, execute=False, publish=False, commit_closeout=False, scope_reason=None, handoff_pr=None, fast=None):
    if not re.fullmatch(r'[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+', repository):
        raise ValueError('Invalid GitHub repository')
    if not entries: raise ValueError('Product release requires at least one component')
    if commit_closeout and not publish: raise ValueError('Committing closeout requires publication')
    components = [component_plan(entry) for entry in entries]
    candidates = [item['candidate'] for item in components]
    if len({candidate['tag'] for candidate in candidates}) != len(candidates):
        raise ValueError('Product release contains duplicate component tags')
    # Validate notes and exact scope before any tag, draft or upload is created.
    preview = render_product(repository, '0.0.0', components)
    scope = pipeline.require_release_scope(candidates, online=execute, reason=scope_reason) if publish or fast else None
    report = {'execute': execute, 'publish': publish, 'identity': preview['identity'],
              'productVersion': 'resolved from existing product tags' if not execute else None,
              'components': [candidate['tag'] for candidate in candidates], 'releaseScope': scope}
    compact = compact_scope(components)
    if compact:
        if fast or scope_reason:
            raise ValueError('Compact release requires the regular complete workflow')
        if scope is None:
            report['releaseScope'] = pipeline.require_release_scope(candidates, online=False, reason=None)
        with tempfile.TemporaryDirectory() as folder:
            report['assets'] = stage_product(components, folder)
        report['publicAssetProfile'] = FIVE
        report['manifestId'] = pipeline.canonical_id(report['assets'])
        if execute:
            if not entries[0].get('compatibility') or not entries[0]['compatibility'].is_file():
                raise ValueError('Missing updater compatibility evidence')
            proof = pipeline.read(entries[0]['compatibility'])
            if (proof.get('identity') != preview['identity']
                    or proof.get('manifestId') != report['manifestId']
                    or not all(isinstance(proof.get(k), str) and proof[k].strip()
                               for k in ('windowsBridgeFirst', 'macBridgeFirst', 'windowsCurrent', 'macCurrent'))
                    or proof.get('result') != 'passed'):
                raise ValueError('Missing or stale updater compatibility evidence')
    if fast:
        report['fastPath'] = {'productTag':fast['lock']['productTag'],'bindingId':fast['binding']['bindingId'],
                              'liveVerified':execute}
    handoff_summary = None
    if handoff_pr is not None:
        from release_handoff import render_verified, update_pr
        handoff_summary = render_verified((c['directory'], c['candidate'], c['acceptance'], c['pending']) for c in components)
        # A communication receipt is not a publication gate. Preserve legacy
        # behavior, but in fast mode defer the remote comment until the draft
        # is verified/published. The immutable acceptance gate already ran.
        if not execute or not fast:
            report['handoff'] = update_pr(repository, handoff_pr, handoff_summary) if execute else handoff_summary
    if not execute: return report
    from contextlib import nullcontext
    stage = fast['clock'].stage if fast else lambda name: nullcontext()
    payload = Path(entries[0]['directory']).resolve().parent / ('publication-product-' + preview['identity'][:16])
    with stage('stage_local'):
        manifest = stage_product(components, payload)
        if compact and manifest != report['assets']:
            raise ValueError('Compact payload changed after preflight')
    with stage('reserve_draft'):
        if fast:
            from release_fastpath import assert_target
            assert_target(fast['target'])
            product, release = reserve_product(repository, components, manifest,
                expected_tag=fast['lock']['productTag'], expected_source=fast['target'])
        else:
            product, release = reserve_product(repository, components, manifest)
    report.update(productVersion=product['tag'][1:], productTag=product['tag'], productTitle=release['name'])
    with stage('component_tags'):
        if release['draft']:
            for candidate in candidates:
                pipeline.ensure_tag(repository, candidate)
    with stage('upload_and_verify_draft'):
        release = pipeline.remote_identity(repository, product['tag'])
        verify_product_release(release, product)
        if release['draft']:
            if {a['name'] for a in release['assets']} - set(manifest):
                raise ValueError('Product draft contains assets outside the accepted scope')
            already_complete = False
            if fast or compact:
                assets = release['assets']
                if len({a['name'] for a in assets}) != len(assets):
                    raise ValueError('Duplicate draft asset identity')
                uploaded = [a for a in assets if a.get('state') == 'uploaded']
                for asset in uploaded:
                    record=manifest[asset['name']]
                    if asset['size'] != record['bytes'] or asset.get('digest') != 'sha256:'+record['sha256']:
                        raise ValueError('Existing uploaded draft bytes differ; stop for investigation')
                already_complete = len(uploaded) == len(manifest)
            if not already_complete:
                pipeline.upload(repository, product['tag'], payload, manifest,
                                payload.parent / (payload.name + '-upload-state.json'), workers=2, require_draft=True)
                release = pipeline.remote_identity(repository, product['tag'])
        if not release['draft'] and PRODUCT_ONLY_MARKER not in release['body']:
            if fast or compact: raise ValueError('Exact current asset inventory required')
            manifest = historical_manifest(components, manifest)
        pipeline.verify_remote(release, manifest)
    if publish and release['draft']:
        with stage('publish'):
            if fast:
                assert_target(fast['target'])
                if not orphan_matches(repository,product['tag'],product['identity'],expected_source=fast['target']):
                    raise ValueError('Product tag target changed')
                # Recheck draft after upload and before the irreversible edit.
                release = pipeline.remote_identity(repository,product['tag'])
                verify_product_release(release,product)
                pipeline.verify_remote(release,manifest)
                if not release['draft']: raise ValueError('Draft changed during promotion')
                current_number = tuple(map(int,product['tag'][1:].split('.')))
                if any(not r.get('draft') and not r.get('prerelease') and
                       valid_product_tag(r.get('tag_name','')) and
                       tuple(map(int,r['tag_name'][1:].split('.'))) > current_number
                       for r in public_releases(repository)):
                    raise ValueError('A newer product release became public during upload')
            pipeline.run_cli(['release', 'edit', product['tag'], '--repo', repository, '--draft=false', '--latest=true'], timeout=120)
            release = pipeline.remote_identity(repository, product['tag'])
            verify_product_release(release, product)
            pipeline.verify_remote(release, manifest)
            if release['draft']: raise ValueError('Product release remained a draft')
    if fast and publish:
        from release_fastpath import verify_public
        with stage('public_download_verified'):
            report['publishedAt']=verify_public(repository,product['tag'],manifest)
            fast['clock'].public_verified(report['publishedAt'])
    report['published'] = not release['draft']
    report['url'] = release['html_url']
    if fast and handoff_summary is not None:
        # Record one successful handoff per immutable binding. Updating an
        # informational PR comment is not required to make downloads public.
        clock=fast['clock']
        previous=clock.data.get('handoff')
        if previous and previous.get('completed') and previous.get('bindingId')==fast['binding']['bindingId']:
            report['handoff']={**previous,'reused':True}
        else:
            try:
                with stage('handoff_nonblocking'):
                    from release_handoff import update_pr
                    url=update_pr(repository,handoff_pr,handoff_summary)
                receipt={'completed':True,'bindingId':fast['binding']['bindingId'],'url':url}
            except (ValueError,OSError,subprocess.SubprocessError) as error:
                receipt={'completed':False,'bindingId':fast['binding']['bindingId'],'errorClass':type(error).__name__}
            clock.data['handoff']=receipt
            pipeline.write(clock.path,clock.data)
            report['handoff']=receipt
    try:
        if publish:
            with stage('github_closeout'):
                report['closeout'] = pipeline.closeout(repository=repository, commit=commit_closeout, product_tag=product['tag'])
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        report['closeout'] = {'completed': False, 'errorClass': type(error).__name__, 'productTag': product['tag']}
        raise
    finally:
        pipeline.write(payload.parent / ('promotion-product-' + preview['identity'][:16] + '.json'), report)
    return report


def release_entries(plan, allow_deferred=False):
    plan = Path(plan).resolve()
    data = pipeline.read(plan)
    if data.get('schemaVersion') != (2 if 'publicAssetProfile' in data else 1) or not data.get('candidates'):
        raise ValueError('Expected a nonempty release-set plan')
    profile = data.get('publicAssetProfile')
    if 'publicAssetProfile' in data and (profile != FIVE or 'fastPath' in data or allow_deferred):
        raise ValueError('Invalid public asset profile or incompatible mode')
    entries = []
    for item in data['candidates']:
        options = {}
        if profile:
            pipeline.sha(item.get('sourceCommit') or '')
            options = {'profile': profile, 'compatibility': plan.parent / 'updater-compatibility.json'}
        entries.append({**options, 'directory': (plan.parent / item['directory']).resolve(),
                        'acceptance': (plan.parent / item['acceptance']).resolve(),
                        'expected_source': item.get('sourceCommit'), 'allow_deferred': allow_deferred,
                        'minimal_bridge_assets': item.get('minimalBridgeAssets', False),
                        'minimal_tab5_assets': item.get('minimalTab5Assets', False)})
    return data, entries


def promote_product_set(plan, *, execute=False, publish=False, commit_closeout=False, allow_deferred=False,
                        scope_reason=None, handoff_pr=None, confirmed_at=None):
    data, entries = release_entries(plan, allow_deferred)
    # Newly planned manual releases designate their publisher before native
    # builds. Repeat the metadata identity check before any mutation. Legacy
    # plans and the existing GitHub Actions token path retain compatibility.
    if "publisher" in data:
        from native_release_preflight import publisher_probe
        import sys
        publisher = data["publisher"]
        if (not isinstance(publisher, dict) or set(publisher) != {"platform", "account"}
                or publisher["platform"] not in ("windows", "macos", "cloud")
                or not isinstance(publisher["account"], str) or not publisher["account"]):
            raise ValueError("Expected publisher platform and authenticated account")
        if execute:
            actual = {"win32":"windows", "darwin":"macos"}.get(sys.platform,"cloud")
            if publisher["platform"] != actual:
                raise ValueError("This is not the selected publisher platform")
            identity = publisher_probe(data["repository"])
            if identity["publisherAccount"].lower() != publisher["account"].lower():
                raise ValueError("This is not the selected authenticated publisher account")
    fast = None
    if 'fastPath' in data:
        from release_fastpath import verify_binding, live_gate, Clock, require
        require(not allow_deferred and scope_reason is None, 'Fast path requires complete scoped acceptance')
        require('publisher' in data, 'Fast path requires a selected publisher')
        lock,binding = verify_binding(Path(plan),data,entries)
        require(handoff_pr in (None,lock['releasePr']), 'Fast path handoff must use the frozen release PR')
        fast = {'lock':lock,'binding':binding}
        if execute:
            require(not publish or bool(confirmed_at), 'Use the actual user confirmation timestamp with --confirmed-at')
            clock=Clock(Path(plan).resolve().parent/data['fastPath']['timing'],lock,binding,confirmed_at)
            with clock.stage('live_pr_ci_gate'):
                target=live_gate(lock)
            fast.update(clock=clock,target=target)
            with clock.stage('promote_set'):
                return promote_product(entries,data['repository'],execute=execute,publish=publish,
                           commit_closeout=commit_closeout,scope_reason=scope_reason,
                           handoff_pr=handoff_pr if handoff_pr is not None else data.get('releasePr'),fast=fast)
    elif confirmed_at:
        raise ValueError('--confirmed-at requires a fast-path plan')
    options={'fast':fast} if fast else {}
    return promote_product(entries, data['repository'], execute=execute, publish=publish,
                           commit_closeout=commit_closeout, scope_reason=scope_reason,
                           handoff_pr=handoff_pr if handoff_pr is not None else data.get('releasePr'),**options)
