"""Recorded map topology and visits for the single-run map."""
import json
import math


def room_display_states(result):
    """Observed room colors; a resume is never another spawn."""
    states={row['roomId']:'visited' for row in result['room_visits']}
    for row in result['events']:
        if row.get('eventKind')!='signal' and row['eventName']=='room.completed': states[row['subjectId']]='completed'
    for row in result['room_visits']:
        if row.get('arrivalKind')=='spawn': states[row['roomId']]='spawn'
    for row in result['events']:
        if row.get('eventKind')=='signal': continue
        if row['eventName']=='combat.ended' and row.get('hasValue') and row.get('context'):
            room=row['context']
            if row['value']==1:
                states[room]='combat_won'
            elif row['value']==0: states[room]='death'
        elif row['eventName']=='player.died' and row.get('subjectId'): states[row['subjectId']]='death'
    return states


def analyze_navigation(records, runs, warnings):
    tables = {key: [] for key in ('maps', 'map_nodes', 'map_edges', 'room_visits')}
    def metadata(row):
        return {field: row.get(field, '') for field in
                ('gameVersion', 'runId', 'sessionId', 'profileId', 'sequence', 'utc', 'elapsedSeconds')}
    seen = set()
    rows = []
    for row in records:
        key = (row['sessionId'], row['sequence'])
        if key in seen or row.get('eventKind') == 'signal': continue
        seen.add(key)
        if (row.get('gameVersion', ''), row.get('runId', '')) in runs: rows.append(row)
    snapshots = {}
    for row in rows:
        event = row['eventName']
        meta = metadata(row)
        if event == 'map.snapshot':
            try:
                data = json.loads(row.get('detailsJson', ''))
                if not isinstance(data, dict) or data.get('version') != 1: raise ValueError('unsupported detail version')
                nodes, edges = data.get('nodes'), data.get('edges')
                if not row.get('subjectId') or not isinstance(nodes, list) or not isinstance(edges, list):
                    raise ValueError('missing map identity/nodes/edges')
                ids = set()
                prepared = []
                for node in nodes:
                    if not isinstance(node, dict) or not node.get('id') or node['id'] in ids:
                        raise ValueError('invalid/duplicate room ID')
                    if any(not isinstance(node.get(c), (int, float)) or isinstance(node[c], bool) or not math.isfinite(node[c]) for c in ('x', 'y', 'z')):
                        raise ValueError('invalid room coordinates')
                    ids.add(node['id'])
                    prepared.append(dict(meta, mapId=row['subjectId'], roomId=node['id'],
                        **{field: node.get(field) for field in ('x', 'y', 'z', 'hasEnemy', 'hasTreasure', 'enemyId')}))
                if any(not isinstance(edge, dict) or edge.get('source') not in ids or edge.get('target') not in ids for edge in edges):
                    raise ValueError('edge references unknown room')
                tables['maps'].append(dict(meta, mapId=row['subjectId'], layoutHash=data.get('layoutHash', ''), nodeCount=len(nodes), edgeCount=len(edges)))
                tables['map_nodes'].extend(prepared)
                tables['map_edges'].extend(dict(meta, mapId=row['subjectId'], source=edge['source'], target=edge['target'], direction=edge.get('direction', '')) for edge in edges)
                snapshots.setdefault((row.get('gameVersion', ''), row['runId'], row['sessionId']), []).append(
                    (row['sequence'], row['subjectId']))
            except (ValueError, TypeError, KeyError) as error:
                warnings.append(f'{event}: invalid details ({error}) in {row["sessionId"]}:{row["sequence"]}')
    segments, visit_counts = {}, {}
    for row in sorted(rows, key=lambda r: (r['sessionId'], r['sequence'])):
        key = (row.get('gameVersion', ''), row['runId'], row['sessionId'])
        if row['eventName'] == 'run.started':
            segments[key] = row['sequence']
        elif row['eventName'] == 'room.entered' and row.get('subjectId'):
            visit_counts[key] = visit_counts.get(key, 0) + 1
            candidates = [item for item in snapshots.get(key, []) if item[0] <= row['sequence']]
            snapshot = max(candidates) if candidates else None
            visit = dict(metadata(row), startSequence=segments.get(key, 0), visitIndex=visit_counts[key],
                         roomId=row['subjectId'], mapId=snapshot[1] if snapshot else '', arrivalKind=row.get('context', ''))
            tables['room_visits'].append(visit)
    return tables
