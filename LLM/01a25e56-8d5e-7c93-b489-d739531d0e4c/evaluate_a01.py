import hashlib
import json
from datetime import datetime, timezone
from pathlib import Path
import unicodedata

root = Path(__file__).parent
run = root / 'stage2-a01'
output = root / 'evaluation-a01-v1'
output.mkdir(exist_ok=False)
reference = 'Olá maestro, estou de volta. Prometo não quebrar nada hoje. Quais os planos? Se precisar de algo, me chama.'

def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

for entry in json.loads((run / 'SHA256SUMS.json').read_text(encoding='utf-8-sig')):
    assert sha256(run / entry['file']) == entry['sha256'], entry['file']

def edits(reference_units, hypothesis_units):
    previous = list(range(len(hypothesis_units) + 1))
    for row, expected in enumerate(reference_units, 1):
        current = [row]
        for column, actual in enumerate(hypothesis_units, 1):
            current.append(min(previous[column] + 1, current[column - 1] + 1,
                               previous[column - 1] + (expected != actual)))
        previous = current
    return previous[-1]

def normalized(text):
    text = unicodedata.normalize('NFC', text).casefold()
    return ' '.join(''.join(' ' if unicodedata.category(character).startswith('P') else character
                            for character in text).split())

def metrics(expected, actual):
    words = expected.split()
    word_edits = edits(words, actual.split())
    character_edits = edits(expected, actual)
    return {'reference_words': len(words), 'reference_characters': len(expected),
            'word_edits': word_edits, 'character_edits': character_edits,
            'wer': word_edits / len(words), 'cer': character_edits / len(expected)}

(output / 'human-literal-reference.txt').write_text(reference, encoding='utf-8')
result = json.loads((run / 'result.json').read_text(encoding='utf-8-sig'))
evaluation = {
    'run_id': result['run_id'], 'evaluation_id': 'A01-ola-maestro-001-evaluation-v1',
    'evaluated_utc': datetime.now(timezone.utc).isoformat(),
    'status': 'asr_scored_against_user_supplied_literal_reference',
    'human_literal_reference': reference, 'reference_source': 'User supplied verbatim in chat',
    'source_result_sha256': sha256(run / 'result.json'),
    'source_manifest_sha256': sha256(run / 'SHA256SUMS.json'),
    'method': {
        'distance': 'Levenshtein edit distance, unit cost for substitution/insertion/deletion',
        'strict': 'No text normalization. WER tokenizes on whitespace. CER counts Unicode code points including spaces and punctuation. Quotation marks delimiting the user reference are excluded.',
        'normalized': 'Unicode NFC, casefold, punctuation replaced with spaces, whitespace collapsed, diacritics preserved. CER includes remaining spaces.',
        'rate': 'edit distance divided by number of reference units; 0.0 means 0%'
    },
    'asr': [], 'final_intent': None,
    'scope': 'Scores apply to this one 8.124-second supplied recording. Live capture and manual stopping remain untested.'
}
for item in result['asr']:
    text = item['raw_text']
    evaluation['asr'].append({'input': item['input'], 'input_sha256': item['input_sha256'],
                              'raw_asr': text, 'exact_match': text == reference,
                              'strict': metrics(reference, text),
                              'normalized': metrics(normalized(reference), normalized(text))})
(output / 'evaluation.json').write_text(json.dumps(evaluation, ensure_ascii=False, indent=2), encoding='utf-8')
(output / 'evaluate_a01.py').write_bytes(Path(__file__).read_bytes())
checksums = [{'file': path.name, 'sha256': sha256(path)} for path in sorted(output.iterdir()) if path.is_file()]
(output / 'SHA256SUMS.json').write_text(json.dumps(checksums, indent=2), encoding='utf-8')
for entry in checksums:
    assert sha256(output / entry['file']) == entry['sha256']
print(json.dumps(evaluation['asr'], ensure_ascii=False, indent=2))
