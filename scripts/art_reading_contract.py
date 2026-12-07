"""Explicit painting inscription levels; legacy calligraphy scopes stay intact."""
import re
import unicodedata
from collections import Counter
from urllib.parse import urlparse

READABLE = {'source_verified', 'reference_verified'}
STATUSES = READABLE | {'not_available', 'withheld_pending_review'}
PAINTING_LEVELS = {
    'poem_or_colophon': ('painting_poem_or_colophon_transcription', '【完整诗文／题跋】'),
    'title': ('painting_title_transcription', '【题名】'),
    'signature': ('painting_signature_transcription', '【署款】'),
    'partial': ('painting_partial_inscription', '【部分释文】'),
    'uncertain': ('painting_uncertain_inscription', '【存疑释文】'),
}
MUSEUM_PAINTING_INSCRIPTION = 'work_identity_and_museum_transcribed_inscription'


def validate_reading(category, original, sources):
    """Validate portable provenance and labels before any text enters a pack."""
    if not isinstance(original, dict):
        raise ValueError('Invalid original record')
    status = original.get('status')
    if status not in STATUSES:
        raise ValueError('Invalid original review status')
    if status not in READABLE:
        return
    source_id = original.get('sourceId')
    matches = [source for source in sources if isinstance(source, dict) and source.get('id') == source_id]
    # Historical calligraphy can repeat a source ID. Preserve those records,
    # while requiring the reading's actual source to carry a URL and digest.
    proven = [source for source in matches if isinstance(source.get('url'), str)
              and isinstance(source.get('evidenceSha256'), str) and
              urlparse(source.get('url', '')).scheme == 'https'
              and urlparse(source.get('url', '')).netloc
              and re.fullmatch(r'[0-9a-fA-F]{64}', source.get('evidenceSha256', ''))]
    if not source_id or not proven:
        raise ValueError('Reviewed original source or evidence digest missing')
    if category != 'painting':
        return
    level = original.get('readingLevel')
    if level not in PAINTING_LEVELS:
        raise ValueError('Painting original requires an explicit reading level')
    scope, marker = PAINTING_LEVELS[level]
    text = original.get('text', '')
    if not isinstance(text, str) or not isinstance(original.get('explanation'), str):
        raise ValueError('Painting original text and explanation must be strings')
    if (status != 'source_verified' or level == 'uncertain' or original.get('scope') != scope
            or not original.get('explanation', '').startswith(marker)
            or not any(source.get('locator') for source in proven)):
        raise ValueError('Painting original scope, source locator or visible marker mismatch')
    # A romanized title or transliteration is evidence about a work, not its
    # original written script. Non-Latin letters admit Han/kana and other scripts.
    if (original.get('isRomanized') or original.get('script') == 'romanized'
            or not any(unicodedata.category(char).startswith('L')
                       and 'LATIN' not in unicodedata.name(char, 'LATIN') for char in text)):
        raise ValueError('Romanized painting text cannot be published as an original')
    if 'completeReferenceText' in original and original['completeReferenceText'] != text:
        raise ValueError('Painting inscription cannot be expanded with a reference composition')


def reading_statistics(works):
    result = {}
    for category in sorted({work['category'] for work in works}):
        originals = [work['transcription'] for work in works if work['category'] == category]
        statuses = Counter(original['status'] for original in originals)
        levels = Counter(original.get('readingLevel') or
                         ('legacy_reviewed' if original['status'] in READABLE else original['status'])
                         for original in originals)
        result[category] = {'totalWorks': len(originals), 'statuses': dict(sorted(statuses.items())),
                            'readingLevels': dict(sorted(levels.items())),
                            'readable': sum(statuses[status] for status in READABLE)}
    return result
