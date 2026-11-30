"""Export the notebook's recorded-data selection to Tools/Metrics/exports."""
import argparse
import csv
import json
import re
from pathlib import Path

from metrics_analysis import FIELDS, PROFILE_COLUMNS, analyze, load_records, select_records

EXPORT_ROOT = Path(__file__).resolve().parent / 'exports'
IDENTITY = ('gameVersion', 'runId')
TOTALS = ('completed', 'wins', 'defeats', 'damageReceived', 'meanDamageReceived', 'damageSamples',
          'playerTurns', 'meanPlayerTurns', 'turnSamples')
INITIATION = ('playerInitiated', 'forcedExit', 'unknownInitiation')
ENCOUNTER = IDENTITY + ('sessionId', 'combatId', 'profileId', 'endProfileId', 'enemyId', 'enemyName',
                       'initiation', 'damageReceived', 'playerTurns')
TABLES = {
    'summary': TOTALS + INITIATION,
    'run_summary': IDENTITY + TOTALS + INITIATION + ('incompleteCombats',),
    'combats': ENCOUNTER + ('enemyKey', 'victory'),
    'combat_summary': ('enemyKey', 'enemyName') + TOTALS,
    'incomplete_combats': ENCOUNTER + ('outcome',),
    'player_profiles': PROFILE_COLUMNS,
    'profile_decks': IDENTITY + ('sessionId', 'profileId', 'slot', 'cardId', 'displayName', 'level', 'idSource'),
    'signals': FIELDS,
    'signal_summary': IDENTITY + ('eventName', 'count'),
    'decisions': IDENTITY + ('sessionId', 'decisionId', 'profileId', 'context', 'outcome', 'seconds', 'selectedId'),
    'decision_summary': ('context', 'confirmed', 'cancelled', 'incomplete', 'meanSeconds', 'medianSeconds'),
    'map_nodes': IDENTITY + ('sessionId', 'mapId', 'roomId', 'x', 'y', 'z', 'hasEnemy', 'hasTreasure', 'enemyId'),
    'map_edges': IDENTITY + ('sessionId', 'mapId', 'source', 'target', 'direction'),
    'room_visits': IDENTITY + ('sessionId', 'profileId', 'utc', 'sequence', 'roomId', 'mapId', 'arrivalKind'),
}


def csv_value(value):
    if isinstance(value, (list, dict)):
        value = json.dumps(value, ensure_ascii=False)
    if isinstance(value, str) and value.lstrip().startswith(('=', '+', '-', '@')):
        return "'" + value
    return value


def export_analysis(result):
    """Reuse an already calculated report; missing values remain empty cells."""
    if not result['run_summary']:
        raise ValueError('The selection contains no recorded runs to export.')
    runs = result['run_summary']
    label = 'run_' + re.sub(r'[^A-Za-z0-9._-]', '_', runs[0]['runId']) if len(runs) == 1 else 'all_runs'
    destination = EXPORT_ROOT / label
    destination.mkdir(parents=True, exist_ok=True)
    counts = {}
    for name, columns in TABLES.items():
        rows = [result['summary']] if name == 'summary' else result[name]
        if name == 'combat_summary' and len(runs) > 1:
            columns = (*columns, 'winRate')
        with (destination / (name + '.csv')).open('w', encoding='utf-8-sig', newline='') as stream:
            writer = csv.DictWriter(stream, fieldnames=columns, extrasaction='ignore')
            writer.writeheader()
            for row in rows:
                writer.writerow({key: csv_value(row.get(key)) for key in columns})
        counts[name] = len(rows)
    (destination / 'selection.json').write_text(json.dumps({
        'runs': [{key: row[key] for key in IDENTITY} for row in runs],
        'rows': counts,
        'encoding': 'UTF-8 with BOM', 'delimiter': ',',
        'missingValues': 'Empty cells; recorded zero remains zero.',
        'mapData': 'Recorded topology; hasEnemy/hasTreasure describe the generated map, including unvisited rooms.',
    }, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
    (destination / 'warnings.txt').write_text('\n'.join(result['warnings']), encoding='utf-8')
    return destination, counts


def export(source, run_id=None, game_version=None, save_slot=None):
    records, warnings = load_records(source)
    selected = select_records(records, run_id, game_version, save_slot)
    return export_analysis(analyze(selected, warnings))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path, help='Recordings folder or one JSONL file')
    parser.add_argument('--run-id', help='One run; omit to export all selected runs')
    parser.add_argument('--game-version', help='Optional game-version filter')
    parser.add_argument('--save-slot', type=int, help='Optional save-slot filter')
    args = parser.parse_args()
    folder, counts = export(args.input, args.run_id, args.game_version, args.save_slot)
    print(f'Exported {len(counts)} CSV files to {folder}')
    print(', '.join(f'{name}: {count}' for name, count in counts.items()))
