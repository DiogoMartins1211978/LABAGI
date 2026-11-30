"""Recorded PlayerProfiles, three combat metrics and the single-run map."""
import json
import math
import re
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path
from statistics import mean, median
from navigation_analysis import analyze_navigation

# --- RECORD CONTRACT ---

FIELDS = ('schemaVersion', 'eventKind', 'sessionId', 'runId', 'gameVersion',
          'sequence', 'utc', 'elapsedSeconds', 'eventName', 'subjectId',
          'decisionId', 'context', 'outcome', 'hasValue', 'value', 'profileId', 'profileJson', 'detailsJson')
TEXT_FIELDS = set(FIELDS) - {'schemaVersion', 'sequence', 'elapsedSeconds', 'hasValue', 'value'}
PROFILE_COLUMNS = ('gameVersion', 'runId', 'sessionId', 'profileId', 'utc', 'sequence', 'elapsedSeconds', 'profileVersion') + tuple(
    section + '.' + field for section, fields in (
        ('save', 'runId slot launchKind formatVersion loadedFormatVersion lastSavedUtc scene layoutHash roomId collectionCount deckCount deck'),
        ('system', 'platform operatingSystem deviceType language unityVersion isEditor xrActive multiplayer captureStatus unavailableFields'),
        ('location', 'status origin precision catalog hasPosition hasAccuracy accuracyMetres regionsReady regionIds availability unavailableFields'),
        ('settings', 'masterVolume playerVoiceVolume ambientVolume enemiesVolume cardsVolume menuSfxVolume spokenMenus controlsRemapped textSizeIndex textSize textScale')
    ) for field in fields.split())


def finite_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def timestamp(row):
    return datetime.fromisoformat(row['utc'].replace('Z', '+00:00')).timestamp()


# --- FILE INPUT ---

def load_records(source):
    source = Path(source)
    files = [source] if source.is_file() else sorted(source.glob('*.jsonl'))
    if not files:
        raise ValueError(f'No JSONL files found in {source}')
    records, warnings, seen = [], [], set()
    # Read sessions independently so a damaged recording can be traced to its file.
    for file in files:
        for number, line in enumerate(file.read_text(encoding='utf-8-sig').splitlines(), 1):
            if not line.strip():
                continue
            try:
                row = json.loads(line)
                if not isinstance(row, dict) or row.get('schemaVersion') != 1:
                    raise ValueError('unsupported schema')
                if not row.get('sessionId') or not row.get('eventName'):
                    raise ValueError('missing session/event name')
                if type(row.get('sequence')) is not int or row['sequence'] < 1:
                    raise ValueError('invalid sequence')
                for field in TEXT_FIELDS:
                    if row.get(field) is None:
                        row[field] = ''
                    if not isinstance(row.get(field, ''), str):
                        raise ValueError(f'invalid text field: {field}')
                # Require timezone-aware timestamps before ordering different sessions.
                parsed = datetime.fromisoformat(row['utc'].replace('Z', '+00:00'))
                if parsed.tzinfo is None:
                    raise ValueError('UTC timestamp needs a timezone')
                if not finite_number(row.get('elapsedSeconds')) or row['elapsedSeconds'] < 0:
                    raise ValueError('invalid elapsed time')
                if type(row.get('hasValue')) is not bool:
                    raise ValueError('invalid hasValue')
                if row['hasValue'] and not finite_number(row.get('value')):
                    raise ValueError('invalid numeric value')
                key = (row['sessionId'], row['sequence'])
                if key in seen:
                    raise ValueError('duplicate session/sequence')
                seen.add(key)
                records.append(row)
            except (ValueError, KeyError, TypeError) as error:
                # A partial final line must not discard the rest of a session
                warnings.append(f'{file.name}:{number}: skipped ({error})')
    # UTC orders sessions; sequence resolves records captured at the same instant.
    records.sort(key=lambda row: (timestamp(row), row['sessionId'], row['sequence']))
    return records, warnings


# --- GROUPING ---

def run_key(row):
    # Run IDs stay stable when a saved attempt resumes in another session.
    return (row.get('gameVersion', ''), row.get('runId', ''))


def identity(key):
    return dict(zip(('gameVersion', 'runId'), key))


def player_profiles(records, runs, warnings):
    profiles, seen = [], set()
    for row in records:
        if row.get('eventKind') == 'signal' or row['eventName'] != 'player.profile':
            continue
        key = (row['sessionId'], row.get('profileId', ''))
        try:
            if not key[1] or row.get('subjectId') != key[1]:
                raise ValueError('missing or inconsistent profile ID')
            if run_key(row) not in runs or timestamp(row) < timestamp(runs[run_key(row)]):
                raise ValueError('missing preceding run.started')
            if key in seen:
                raise ValueError('duplicate profile ID')
            payload = json.loads(row.get('profileJson', ''))
            if not isinstance(payload, dict) or payload.get('version') != 1:
                raise ValueError('unsupported profile version')
            if any(not isinstance(payload.get(section), dict) for section in ('save', 'system', 'location', 'settings')):
                raise ValueError('missing profile section')
            if payload['save'].get('runId') != row.get('runId'):
                raise ValueError('profile belongs to another run')
            flat = {field: row.get(field, '') for field in PROFILE_COLUMNS[:7]}
            flat['profileVersion'] = payload['version']
            for field in PROFILE_COLUMNS[8:]:
                section, name = field.split('.')
                value = payload[section].get(name)
                if name in payload[section].get('unavailableFields', []):
                    value = None
                if field == 'location.accuracyMetres' and not payload['location'].get('hasAccuracy'):
                    value = None
                if field == 'save.loadedFormatVersion' and not value:
                    value = None
                flat[field] = json.dumps(value, ensure_ascii=False) if isinstance(value, (dict, list)) else value
            profiles.append(flat)
            seen.add(key)
        except (ValueError, TypeError) as error:
            warnings.append(f'player.profile: ignored ({error}) for {key}')
    missing = {(row['sessionId'], row.get('profileId', '')) for row in records
               if row.get('profileId') and row.get('eventKind') != 'signal'} - seen
    for key in sorted(missing):
        warnings.append(f'profileId has no valid snapshot: {key}')
    return profiles


def select_records(records, run_id=None, game_version=None, save_slot=None):
    """No run ID means all runs. Optional filters never select a latest run implicitly."""
    if isinstance(run_id, str):
        run_id = run_id.strip()
        if not run_id or run_id.casefold() == 'none':
            run_id = None
    selected = [row for row in records if (row.get('runId') or
                (run_id is None and save_slot is None and row.get('eventKind') == 'signal'))
                and (run_id is None or row['runId'] == run_id)
                and (game_version is None or row.get('gameVersion') == game_version)]
    if save_slot is not None:
        slots = {}
        for row in selected:
            if row['eventName'] != 'player.profile':
                continue
            try:
                slots[(row['sessionId'], row['profileId'])] = json.loads(row['profileJson'])['save']['slot']
            except (ValueError, KeyError, TypeError):
                continue
        groups = defaultdict(set)
        for row in selected:
            slot = slots.get((row['sessionId'], row.get('profileId', '')))
            if slot is not None:
                groups[(*run_key(row), row['sessionId'])].add(slot)
        selected = [row for row in selected if
                    slots.get((row['sessionId'], row.get('profileId', ''))) == save_slot or
                    ((not row.get('profileId') or row['eventName'] == 'run.started') and
                     groups[(*run_key(row), row['sessionId'])] == {save_slot})]
    if not selected:
        available = sorted({run_key(row) for row in records if row.get('runId')})
        session_runs = sorted({row['runId'] for row in records
                               if row.get('runId') and row['sessionId'] == run_id})
        message = f'No matching recorded runs (RUN_ID={run_id!r}, SAVE_SLOT={save_slot!r}, GAME_VERSION={game_version!r}).'
        if session_runs:
            message += '\nThis is a session ID (JSONL filename), not a run ID. Its runs: ' + ', '.join(session_runs)
        message += '\nAvailable run IDs (game version):\n' + '\n'.join(
            f'  {run} ({version})' for version, run in available)
        message += '\nUse RUN_ID = None for all runs, or RUN_ID = "<run ID>" for one run.'
        raise ValueError(message)
    if run_id is not None and len({run_key(row) for row in selected}) > 1:
        raise ValueError('RUN_ID appears in multiple game versions. Set GAME_VERSION.')
    return selected


def enemy_label(name):
    # DungeonGenerator names instances "{room.id}_Enemy_{entry.enemy}".
    # Remove that exact instance prefix, keeping the enemy type, never the room.
    name = name.split('_Enemy_', 1)[-1].removesuffix('(Clone)').strip()
    return re.sub(r'Enemy$', '', name) or 'Unavailable'


def combat_totals(items):
    """Incomplete measurements stay missing; recorded zero remains a valid value."""
    result = dict(completed=len(items), wins=sum(row['victory'] for row in items),
                  defeats=sum(not row['victory'] for row in items))
    for field, total, average, samples in (
        ('damageReceived', 'damageReceived', 'meanDamageReceived', 'damageSamples'),
        ('playerTurns', 'playerTurns', 'meanPlayerTurns', 'turnSamples')):
        measured = [row[field] for row in items if row[field] is not None]
        result[total] = sum(measured) if items and len(measured) == len(items) else None
        result[average] = mean(measured) if measured else None
        result[samples] = len(measured)
    return result


def initiation_totals(items):
    return dict(playerInitiated=sum(row['initiation'] == 'player_initiated' for row in items),
                forcedExit=sum(row['initiation'] == 'forced_exit' for row in items),
                unknownInitiation=sum(row['initiation'] == 'unknown' for row in items))


def analyze_observations(records, warnings):
    signals = [row for row in records if row.get('eventKind') == 'signal']
    counts = Counter((*run_key(row), row['eventName']) for row in signals)
    signal_summary = [dict(identity(key[:2]), eventName=key[2], count=count)
                      for key, count in sorted(counts.items())]
    starts, ends = {}, {}
    for row in records:
        if row.get('eventKind') == 'signal' or row['eventName'] not in ('decision.started', 'decision.ended'):
            continue
        key = (row['sessionId'], row.get('decisionId', ''))
        if not key[1]:
            warnings.append(f"{row['eventName']}: missing decision ID")
            continue
        target = starts if row['eventName'] == 'decision.started' else ends
        if key in target:
            warnings.append(f"{row['eventName']}: repeated decision ignored for {key}")
        else:
            target[key] = row
    decisions = []
    groups = defaultdict(lambda: dict(times=[], cancelled=0, incomplete=0))
    for key, start in starts.items():
        end = ends.get(key)
        context = start.get('context', '')
        outcome, seconds, selected = 'incomplete', None, ''
        if end is not None:
            valid = (run_key(start) == run_key(end) and end['sequence'] > start['sequence']
                     and end.get('context', '') == context and end.get('outcome') in ('confirmed', 'cancelled')
                     and end.get('hasValue') and finite_number(end.get('value')) and end['value'] >= 0)
            if valid:
                outcome, seconds, selected = end['outcome'], end['value'], end.get('subjectId', '')
            else:
                warnings.append(f'decision.ended: invalid completion treated as incomplete for {key}')
        group = groups[context]
        if outcome == 'confirmed':
            group['times'].append(seconds)
        else:
            group[outcome] += 1
        decisions.append(dict(identity(run_key(start)), sessionId=key[0], decisionId=key[1],
                              profileId=start.get('profileId', ''), context=context, outcome=outcome,
                              seconds=seconds, selectedId=selected))
    for key in ends.keys() - starts.keys():
        warnings.append(f'decision.ended: missing matching start for {key}')
    summaries = [dict(context=context, confirmed=len(group['times']), cancelled=group['cancelled'],
                     incomplete=group['incomplete'], meanSeconds=mean(group['times']) if group['times'] else None,
                     medianSeconds=median(group['times']) if group['times'] else None)
                 for context, group in sorted(groups.items())]
    return dict(signals=signals, signal_summary=signal_summary, decisions=decisions, decision_summary=summaries)


def analyze(records, warnings=()):
    warnings = list(warnings)
    runs = {}
    for row in records:
        if row.get('eventKind') != 'signal' and row['eventName'] == 'run.started' and row.get('runId'):
            runs.setdefault(run_key(row), row)
    profiles = player_profiles(records, runs, warnings)
    navigation = analyze_navigation(records, runs, warnings)
    starts, modes, ends, aborts, totals, initiations = {}, {}, {}, {}, {}, {}
    damage = defaultdict(list)
    relevant = {'combat.started', 'combat.mode', 'combat.initiation', 'combat.ended', 'combat.aborted',
                'combat.turns', 'combat.damage.received', 'damage.received'}
    for row in records:
        event = row['eventName']
        if row.get('eventKind') == 'signal' or event not in relevant:
            continue
        key = run_key(row)
        subject = row.get('subjectId', '')
        if key not in runs or timestamp(row) < timestamp(runs[key]) or not subject:
            warnings.append(f'{event}: missing preceding run.started or combat ID')
            continue
        key = (*key, subject)
        if event in ('combat.started', 'combat.mode', 'combat.aborted', 'combat.initiation'):
            target = {'combat.started': starts, 'combat.mode': modes, 'combat.aborted': aborts,
                      'combat.initiation': initiations}[event]
            target.setdefault(key, row)
            continue
        value = row.get('value')
        if not row.get('hasValue') or not finite_number(value) or value < 0:
            warnings.append(f'{event}: invalid numeric value for {subject}')
            continue
        if event == 'combat.ended':
            if value not in (0, 1):
                warnings.append(f'{event}: expected 0 or 1 for {subject}')
            elif key in ends:
                warnings.append(f'{event}: repeated result ignored for {subject}')
            else:
                ends[key] = row
        elif event == 'damage.received':
            damage[key].append(value)
        elif event == 'combat.turns' and value != int(value):
            warnings.append(f'{event}: expected integer for {subject}')
        elif (key, event) in totals:
            warnings.append(f'{event}: repeated total ignored for {subject}')
        else:
            totals[(key, event)] = value

    # Positive legacy evidence only: the same room/session's blocked exit
    # immediately around this start. Absence of a blocked exit proves nothing.
    blocked = [row for row in records if row.get('eventKind') != 'signal' and
               (row['eventName'] == 'room.exit.blocked' or
                (row['eventName'] == 'path.chosen' and row.get('outcome') == 'blocked_by_enemy'))]

    def encounter(key):
        start, end, mode = starts.get(key, {}), ends.get(key, aborts.get(key, {})), modes.get(key, {})
        initiation = initiations.get(key, {}).get('outcome', 'unknown')
        if initiation not in ('player_initiated', 'forced_exit', 'unknown'):
            initiation = 'unknown'
        if key not in initiations and start and mode.get('outcome') == 'singleplayer':
            matches = [row for row in blocked if run_key(row) == key[:2]
                       and row['sessionId'] == start['sessionId'] and row['subjectId'] == start.get('context')
                       and abs(row['elapsedSeconds'] - start['elapsedSeconds']) <= .1]
            if matches:
                # Attribute a blocked exit only to the nearest start in that room.
                nearest = min((other for other in starts if other[:2] == key[:2]
                               and starts[other]['sessionId'] == start['sessionId']
                               and starts[other].get('context') == start.get('context')),
                              key=lambda other: min(abs(starts[other]['elapsedSeconds'] - row['elapsedSeconds']) for row in matches))
                if nearest == key:
                    initiation = 'forced_exit'
        received = totals.get((key, 'combat.damage.received'))
        if received is None and damage[key]:
            received = sum(damage[key])
        return dict(identity(key[:2]), combatId=key[2],
                    sessionId=start.get('sessionId', end.get('sessionId', '')),
                    profileId=start.get('profileId', ''), endProfileId=end.get('profileId', ''),
                    enemyId=mode.get('context', ''), enemyName=enemy_label(start.get('outcome', '')), initiation=initiation,
                    damageReceived=received, playerTurns=totals.get((key, 'combat.turns')))

    combats = [dict(encounter(key), victory=bool(row['value'])) for key, row in ends.items()]
    incomplete = [dict(encounter(key), outcome='interrupted' if key in aborts else 'incomplete')
                  for key in dict.fromkeys([*starts, *aborts]) if key not in ends]
    # Prefer catalogue identity. Legacy instances without it join the same type
    # only when the known name-to-ID mapping is unambiguous.
    aliases = defaultdict(set)
    for row in combats:
        if row['enemyId']:
            aliases[row['enemyName']].add(row['enemyId'])
    groups = defaultdict(list)
    for row in combats:
        known = aliases[row['enemyName']]
        row['enemyKey'] = row['enemyId'] or (next(iter(known)) if len(known) == 1 else 'name:' + row['enemyName'])
        groups[row['enemyKey']].append(row)
    multiple = len(runs) > 1
    summary = []
    for enemy, items in sorted(groups.items()):
        item = dict(enemyKey=enemy, enemyName=items[0]['enemyName'], **combat_totals(items))
        if multiple:
            item['winRate'] = item['wins'] / item['completed']
        summary.append(item)
    encounters = combats + incomplete
    run_summary = [dict(identity(key), **combat_totals([row for row in combats if run_key(row) == key]),
                        **initiation_totals([row for row in encounters if run_key(row) == key]),
                        incompleteCombats=sum(run_key(row) == key for row in incomplete)) for key in runs]
    decks = []
    for profile in profiles:
        try:
            deck = json.loads(profile.get('save.deck') or '[]')
            if not isinstance(deck, list) or any(not isinstance(card, dict) for card in deck):
                raise ValueError('expected card array')
            for card in deck:
                decks.append(dict(identity(run_key(profile)), sessionId=profile['sessionId'], profileId=profile['profileId'],
                                  **{field: card.get(field) for field in ('slot', 'cardId', 'displayName', 'level', 'idSource')}))
        except (ValueError, TypeError) as error:
            warnings.append(f'player.profile deck ignored: {error}')
    observations = analyze_observations(records, warnings)
    return dict(events=records, player_profiles=profiles, profile_decks=decks, combats=combats,
                combat_summary=summary, run_summary=run_summary, summary=dict(combat_totals(combats), **initiation_totals(encounters)),
                incomplete_combats=incomplete, warnings=list(dict.fromkeys(warnings)), **navigation, **observations)
