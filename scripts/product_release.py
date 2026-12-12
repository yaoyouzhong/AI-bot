"""Build one product release from independently accepted component candidates."""
from __future__ import annotations

import hashlib
import json
import re


_PRODUCT_TAG = re.compile(r"v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\Z")
_REPOSITORY = re.compile(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\Z")
_SAFE = re.compile(r"[A-Za-z0-9][A-Za-z0-9_.-]*\Z")
PRODUCT_ONLY_MARKER = '<!-- aibot-product-only -->'

# Original product tags in publication order, including the early prereleases.
_HISTORICAL_PRODUCT_TAGS = (
    'v0.1.1', 'v0.1.2', 'v0.1.3', 'v0.2.0', 'v0.2.1', 'v0.2.2',
    'v0.3.0', 'v0.4.0', 'v0.5.0', 'v0.6.0', 'v0.6.1', 'v0.6.2', 'v0.6.3',
    *(f'v0.6.{patch}' for patch in range(5, 36)),
)
_HISTORICAL_PRODUCT_TITLES = {
    tag: f'AI-bot v1.0.{patch}' for patch, tag in enumerate(_HISTORICAL_PRODUCT_TAGS)
}


def historical_product_title(tag):
    return _HISTORICAL_PRODUCT_TITLES.get(tag)


def valid_product_tag(tag):
    return bool(_PRODUCT_TAG.fullmatch(tag))


def valid_product_title(title, tag):
    """Keep the exact product version while allowing a short user-facing summary."""
    if not valid_product_tag(tag) or not isinstance(title, str) or title != title.strip():
        return False
    if len(title.splitlines()) != 1 or any(ord(char) < 32 or ord(char) == 127 for char in title):
        return False
    for prefix in ('AI-bot ' + tag, tag):
        if title == prefix:
            return True
        if title.startswith((prefix + ' ', prefix + '｜')):
            return bool(title[len(prefix):].strip(' ｜'))
    return False


def next_product_version(tags):
    """Choose the next product patch version, including reserved product tags."""
    versions = [tuple(map(int, match.groups())) for tag in tags if (match := _PRODUCT_TAG.fullmatch(tag))]
    if not versions:
        raise ValueError("Cannot determine the latest product version from existing product tags")
    major, minor, patch = max(versions)
    major, minor, patch = max((major, minor, patch + 1), (1, 0, len(_HISTORICAL_PRODUCT_TAGS)))
    return f"{major}.{minor}.{patch}"


def plan_identity(components):
    """Bind the product page to the exact immutable candidate scopes."""
    identities = []
    for item in components:
        candidate = item["candidate"]
        identities.append({**({"publicAssetProfile": item["profile"]} if item.get("profile") else {}),
                           "candidateId": candidate["candidateId"],
                           "minimalBridgeAssets": bool(item.get("minimal_bridge_assets")),
                           "minimalTab5Assets": bool(item.get("minimal_tab5_assets"))})
    if not identities or len({item['candidateId'] for item in identities}) != len(identities):
        raise ValueError("Product release requires distinct accepted candidates")
    return hashlib.sha256(json.dumps(sorted(identities, key=lambda x: x['candidateId']), sort_keys=True, separators=(',', ':')).encode()).hexdigest()


def split_notes(notes, candidate):
    """Preserve both languages while omitting each component's generic download intro."""
    notes = notes.replace('\r\n', '\n').strip()
    label = {'bridge': '桌面桥接', 'tab5': 'TAB5', 'esp8266': 'ESP8266'}[candidate['component']]
    heading = '## ' + label + ' ' + candidate['version']
    if '\n## English\n' in notes:
        zh, english = notes.split('\n## English\n', 1)
        found = re.search(r'^' + re.escape(heading) + r'[ \t]*$', zh, re.M)
        index = found.start() if found else -1
        if (index < 0 or (index and not zh.startswith('## 下载\n'))
                or re.search(r'^## ', zh[index + len(heading):], re.M)):
            raise ValueError('Component notes do not match the standard release template')
        chinese = zh[index:].strip()
    elif '\n### 中文更新说明\n' in notes and '\n### English release notes\n' in notes:
        _, rest = notes.split('\n### 中文更新说明\n', 1)
        zh, english = rest.split('\n### English release notes\n', 1)
        chinese = heading + '\n\n' + re.sub(r'^(#{4,}) ', lambda m: m.group(1)[1:] + ' ', zh.strip(), flags=re.M)
        english = re.sub(r'^(#{4,}) ', lambda m: m.group(1)[1:] + ' ', english.strip(), flags=re.M)
    else:
        raise ValueError('Product release requires component notes with Chinese and English sections')
    english = english.strip()
    if not english or not chinese: raise ValueError('Component notes must contain both languages')
    return chinese, english


# Future authored notes must keep internal verification in PRs/receipts.
# Preserve historical draft/public retry compatibility, rather than rewriting
# prior accepted bodies or guessing a category from arbitrary prose.
_PUBLIC_CATEGORIES = (("新增", "优化", "修复", "其他"), ("Added", "Improvements", "Fixes", "Other"))
_INTERNAL_NOTES = re.compile(
    r"(?im)^\s*(?:#{2,6}\s+|\*\*)?(?:内部验收|验收边界|验收记录|验收说明|测试过程|测试覆盖|测试日志|"
    r"internal acceptance|validation boundary|acceptance note|acceptance record|validation details|test coverage|test logs)"
    r"(?:\*\*)?(?:\s*$|\s*[:：])"
)


def validate_future_notes(chinese, english):
    signatures = []
    for text, categories in zip((chinese, english), _PUBLIC_CATEGORIES):
        if _INTERNAL_NOTES.search(text):
            raise ValueError("Keep internal validation and testing details in PR/acceptance records, not public notes")
        labels = []
        for match in re.finditer(r"(?m)^(?:#{3,6} (.+)|\*\*(.+)\*\*)\s*$", text):
            label = match[1] or match[2]
            if label not in categories:
                continue
            # A category must have at least one actual change before the next
            # heading/category; never emit empty placeholders.
            rest = text[match.end():]
            next_section = re.search(r"(?m)^(?:#{2,6} |\*\*[^\n]+\*\*\s*$)", rest)
            items = rest[:next_section.start()] if next_section else rest
            if not re.search(r"(?m)^(?:[-*]|[0-9]+\.) .+", items):
                raise ValueError("Public change categories must contain actual items")
            labels.append(categories.index(label))
        if not labels:
            raise ValueError("New product notes require explicit populated change categories")
        signatures.append(labels)
    if signatures[0] != signatures[1]:
        raise ValueError("Chinese and English public change categories disagree")



def render_product(repository, version, components):
    if not _REPOSITORY.fullmatch(repository) or not _PRODUCT_TAG.fullmatch('v' + version):
        raise ValueError('Invalid repository or product version')
    identity = plan_identity(components)
    categories = set()
    downloads, zh_sections, en_sections = [], [], []
    labels = {'bridge': ('桌面桥接', 'Desktop bridge'), 'tab5': ('TAB5 固件', 'TAB5 firmware'), 'esp8266': ('ESP8266 固件', 'ESP8266 firmware')}
    for item in sorted(components, key=lambda item: ({'bridge': 0, 'tab5': 1, 'esp8266': 2}.get(item['candidate']['component'], 9), item['candidate']['candidateId'])):
        candidate = item['candidate']
        component, tag = candidate['component'], candidate['tag']
        if component not in labels or component in categories or not _SAFE.fullmatch(tag):
            raise ValueError('Product release contains a duplicate or invalid component')
        categories.add(component)
        assets = item['downloads']
        if not assets or any(not _SAFE.fullmatch(a['name']) for a in assets):
            raise ValueError('Product release requires known component download assets')
        prefix = f'https://github.com/{repository}/releases/download/v{version}/'
        links = ' · '.join(f"[{a['label']}]({prefix}{a['name']})" for a in assets)
        component_version = candidate['version']
        tab5_version = re.fullmatch(r'0\.2\.(\d+)-ui', component_version) if component == 'tab5' else None
        display_version = tab5_version[1] if tab5_version else component_version
        downloads.append(f"- {labels[component][0]} {display_version}：{links}")
        chinese, english = split_notes(item['notes'], candidate)
        if tuple(map(int, version.split("."))) >= (1, 0, 56):
            validate_future_notes(chinese, english)
        if tab5_version:
            _, heading_end, details = chinese.partition('\n')
            chinese = f"## {labels[component][0]} {display_version}{heading_end}{details}"
        zh_sections.append(chinese)
        nested = re.sub(r'^(#{2,5}) ', lambda m: '#' + m.group(1) + ' ', english, flags=re.M)
        en_sections.append(f"### {labels[component][1]} {display_version}\n\n{nested}")
    marker = '<!-- aibot-product-release:' + identity + ' -->'
    body = ('## 下载\n\n' + '\n'.join(downloads) + '\n\n' + '\n\n'.join(zh_sections)
            + '\n\n## English\n\n' + '\n\n'.join(en_sections) + '\n\n' + PRODUCT_ONLY_MARKER + '\n' + marker + '\n')
    return {'tag': 'v' + version, 'title': 'AI-bot v' + version, 'body': body, 'identity': identity}
