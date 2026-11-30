"""Presentation of recorded profiles and the three core combat measurements."""
from metrics_analysis import run_key, timestamp


def timeline_coordinates(records):
    """Join observed session spans using their monotonic recording clocks."""
    groups = {}
    for row in records:
        groups.setdefault(row['sessionId'], []).append(row)
    ordered = sorted(groups.items(), key=lambda item: min(timestamp(row) for row in item[1]))
    coordinates, sessions, offset = {}, [], 0.0
    for index, (session_id, rows) in enumerate(ordered, 1):
        start = min(row['elapsedSeconds'] for row in rows)
        end = max(row['elapsedSeconds'] for row in rows)
        first = min(rows, key=timestamp)
        last = max(rows, key=timestamp)
        duration = end - start
        for row in rows:
            coordinates[(session_id, row['sequence'])] = offset + row['elapsedSeconds'] - start
        sessions.append(dict(session=f'S{index}', sessionId=session_id, startedUtc=first['utc'],
                             lastRecordedUtc=last['utc'], recordedSeconds=duration,
                             startSeconds=offset, endSeconds=offset + duration))
        offset += duration
    return coordinates, sessions


def scrollable_figure_html(figure):
    """Persist an ordinary Matplotlib figure in a keyboard-scrollable viewport."""
    import base64
    import io
    buffer = io.BytesIO()
    figure.savefig(buffer, format='png', dpi=120, bbox_inches='tight')
    encoded = base64.b64encode(buffer.getvalue()).decode('ascii')
    return ('<div role="region" aria-label="Event chart; scroll horizontally" tabindex="0" '
            'style="width:100%;max-width:100%;overflow-x:auto;overflow-y:hidden;border:1px solid #cbd5e1;">'
            '<img alt="Event counts and selected-session timeline" '
            'style="display:block;max-width:none;max-height:none;width:auto;height:auto;" '
            f'src="data:image/png;base64,{encoded}" /></div>')


def render_report(result):
    import pandas as pd
    import matplotlib.pyplot as plt
    from matplotlib.ticker import MaxNLocator
    from IPython.display import display, Markdown
    from map_plot import plot_run_map

    def table(rows):
        frame = pd.DataFrame(rows)
        display(frame.astype(object).where(frame.notna(), 'Unavailable'))

    multiple = len(result['run_summary']) > 1
    print(f"{len(result['run_summary'])} run(s); {len(result['combats'])} completed combats.")
    for warning in result['warnings']:
        print('Data warning:', warning)
    if result['incomplete_combats']:
        print(f"{len(result['incomplete_combats'])} unfinished/interrupted encounters excluded from combat results.")

    display(Markdown('### PlayerProfile'))
    # Earlier snapshots remain accessible in result, linked by
    # profileId to encounters. Display the latest snapshot of each run.
    latest = {}
    for profile in result['player_profiles']:
        latest[run_key(profile)] = profile
    if multiple:
        table([dict(runId=run['runId'], gameVersion=run['gameVersion'], **{
            field: latest.get(run_key(run), {}).get(field) for field in (
                'save.slot', 'system.operatingSystem', 'location.availability', 'location.regionIds',
                'settings.spokenMenus', 'settings.textSize', 'settings.masterVolume',
                'settings.playerVoiceVolume', 'settings.cardsVolume', 'settings.menuSfxVolume')})
            for run in result['run_summary']])
        print('Set RUN_ID to view that run’s complete profile, audio settings and deck.')
    else:
        for run in result['run_summary']:
            print(f"Run {run['runId']} | Game {run['gameVersion']}")
            profile = latest.get(run_key(run))
            if profile is None:
                print('PlayerProfile unavailable in this recording.')
                continue
            print('Snapshot:', profile['utc'])
            for section in ('save', 'system', 'location', 'settings'):
                display(Markdown(f'**{section.capitalize()}**'))
                table([{'Field': key.split('.', 1)[1], 'Value': value}
                       for key, value in profile.items() if key.startswith(section + '.') and key != 'save.deck'])
            display(Markdown('**Deck**'))
            deck = [row for row in result['profile_decks']
                    if row['profileId'] == profile['profileId'] and row['sessionId'] == profile['sessionId']]
            if deck:
                table([{key: row[key] for key in ('slot', 'cardId', 'displayName', 'level')} for row in deck])
            else:
                print('Empty deck.' if profile.get('save.deck') == '[]' else 'Deck unavailable.')

    display(Markdown('### Combat metrics'))
    summary = result['summary']
    outcome = f"{summary['wins']} victories / {summary['defeats']} defeats"
    if multiple and summary['completed']:
        outcome += f" (win rate: {summary['wins'] / summary['completed']:.1%})"
    def measurement(field, average, samples):
        if not summary[samples]:
            return 'Unavailable'
        total = summary[field]
        text = f'{total:g} total' if total is not None else 'Total unavailable'
        return text + f"; mean {summary[average]:.2f} ({summary[samples]}/{summary['completed']} encounters measured)"
    table([{'Metric': 'Victory / Defeat', 'Result': outcome},
           {'Metric': 'Damage received (HP)', 'Result': measurement('damageReceived', 'meanDamageReceived', 'damageSamples')},
           {'Metric': 'Combat initiation', 'Result': f"{summary['playerInitiated']} player initiated / {summary['forcedExit']} forced by exit attempt / {summary['unknownInitiation']} unknown"}])
    print('Initiation counts include unfinished encounters. Number of turns is shown beside damage for each completed encounter.')
    if multiple:
        display(Markdown('**By run**'))
        table(result['run_summary'])
    elif result['combats']:
        display(Markdown('**Encounters**'))
        table([dict(enemy=row['enemyName'], outcome='Victory' if row['victory'] else 'Defeat', initiation=row['initiation'],
                    damageReceived=row['damageReceived'], playerTurns=row['playerTurns']) for row in result['combats']])
    if result['combat_summary']:
        display(Markdown('**By enemy type**'))
        table(result['combat_summary'])

    if result['combats']:
        fig, axes = plt.subplots(1, 3, figsize=(13, 3.5))
        axes[0].bar(['Victory', 'Defeat'], [summary['wins'], summary['defeats']], color=['#167d8d', '#d1495b'])
        axes[0].set_title('Combat outcomes')
        items = result['combats']
        for field, label, offset, color in (('damageReceived', 'HP lost', -.2, '#3563ad'),
                                           ('playerTurns', 'Turns', .2, '#e49b35')):
            measured = [(i, row[field]) for i, row in enumerate(items, 1) if row[field] is not None]
            axes[1].bar([i + offset for i, value in measured], [value for i, value in measured],
                        width=.38, label=label, color=color)
            for i, row in enumerate(items, 1):
                if row[field] is None:
                    axes[1].text(i + offset, 0, 'N/A', ha='center', va='bottom', fontsize=7, rotation=90)
        axes[1].set_xticks(range(1, len(items) + 1))
        axes[1].set_xlabel('Encounter')
        axes[1].set_title('Damage received and encounter turns')
        axes[1].legend()
        axes[2].bar(['Player\ninitiated', 'Forced by\nexit attempt', 'Unknown'],
                    [summary['playerInitiated'], summary['forcedExit'], summary['unknownInitiation']],
                    color=['#167d8d', '#d1495b', '#94a3b8'])
        axes[2].set_title('Combat initiation')
        for ax in axes:
            ax.yaxis.set_major_locator(MaxNLocator(integer=True))
            ax.set_ylim(bottom=0)
            ax.spines[['top', 'right']].set_visible(False)
        plt.tight_layout()
        plt.show()

    if len(result['run_summary']) == 1:
        display(Markdown('### Map'))
        figure = plot_run_map(result, show_unvisited=True)
        if figure is None:
            print('No recorded map snapshot for this run.')
        else:
            plt.show()


def event_chart_markup(result, events, first_session=1, session_count=3, timeline_zoom=2.0):
    import pandas as pd
    import matplotlib.pyplot as plt
    from matplotlib.ticker import MaxNLocator
    from matplotlib.lines import Line2D
    from collections import Counter
    coordinates, sessions = timeline_coordinates(result['events'])
    if first_session > len(sessions):
        raise ValueError(f'First session must be between 1 and {len(sessions)}.')
    window = sessions[first_session - 1:first_session - 1 + session_count]
    visible_ids = {session['sessionId'] for session in window}
    visible_events = [row for row in events if row['sessionId'] in visible_ids]
    def label(row):
        return row['eventName'] + (' [signal]' if row.get('eventKind') == 'signal' else '')
    counts = Counter(label(row) for row in events)
    labels = list(counts)
    height = max(4, len(labels) * .38)
    fig, (frequency, timeline) = plt.subplots(1, 2, figsize=(5 + 10 * timeline_zoom, height), sharey=True,
                                            gridspec_kw={'width_ratios': [1, 2 * timeline_zoom]})
    colors = ['#d77d25' if name.endswith(' [signal]') else '#3563ad' for name in labels]
    frequency.barh(range(len(labels)), [counts[name] for name in labels], color=colors)
    frequency.set_yticks(range(len(labels)), labels)
    frequency.xaxis.set_major_locator(MaxNLocator(integer=True))
    frequency.set_xlabel('Occurrences')
    frequency.set_title('Event counts')
    positions = {name: i for i, name in enumerate(labels)}
    for kind, color in (('metric', '#3563ad'), ('signal', '#d77d25')):
        rows = [row for row in visible_events if (row.get('eventKind') == 'signal') == (kind == 'signal')]
        if rows:
            timeline.scatter([coordinates[(row['sessionId'], row['sequence'])] / 60 for row in rows],
                             [positions[label(row)] for row in rows], color=color, s=28, alpha=.7)
    for index, session in enumerate(window):
        position = session['startSeconds'] / 60
        if index:
            timeline.axvline(position, color='#64748b', linestyle='--', linewidth=1, alpha=.7)
        timeline.text(position, 1.02, session['session'], transform=timeline.get_xaxis_transform(),
                      fontsize=8, color='#475569', ha='left')
    start_minutes = window[0]['startSeconds'] / 60
    end_minutes = max(window[-1]['endSeconds'] / 60, start_minutes + .01)
    padding = (end_minutes - start_minutes) * .03
    timeline.set_xlim(start_minutes - padding, end_minutes + padding)
    timeline.set_xlabel('Recorded time (minutes; gaps between sessions removed)')
    timeline.set_title(f"Event timeline ({window[0]['session']}–{window[-1]['session']})")
    timeline.grid(axis='x', alpha=.2)
    handles = [Line2D([], [], marker='o', linestyle='', color='#3563ad', label='Gameplay event')]
    if result['signals']:
        handles.append(Line2D([], [], marker='o', linestyle='', color='#d77d25', label='Signal'))
    timeline.legend(handles=handles, loc='best')
    plt.tight_layout()
    markup = scrollable_figure_html(fig)
    plt.close(fig)
    if len(sessions) > 1:
        markup += pd.DataFrame([{key: row[key] for key in ('session', 'startedUtc', 'lastRecordedUtc', 'recordedSeconds')}
                                for row in window]).to_html(index=False)
    caption = (f"<p>Timeline: {window[0]['session']}–{window[-1]['session']} of {len(sessions)} sessions. "
               f"Horizontal zoom: {timeline_zoom:g}×. Counts include the entire selection.</p>")
    return caption + markup


def interactive_event_chart(result, events, first_session=1, session_count=3, timeline_zoom=2.0):
    import ipywidgets as widgets
    total = len(timeline_coordinates(result['events'])[1])
    first = widgets.IntSlider(value=min(first_session, total), min=1, max=total,
                              description='First session', continuous_update=False,
                              style={'description_width': 'initial'}, layout=widgets.Layout(width='340px'))
    count = widgets.BoundedIntText(value=min(session_count, total), min=1, max=total,
                                   description='Sessions', layout=widgets.Layout(width='160px'))
    zoom = widgets.FloatSlider(value=timeline_zoom, min=.5, max=5, step=.25, description='Zoom',
                               readout_format='.2f', continuous_update=False,
                               layout=widgets.Layout(width='340px'))
    smaller = widgets.Button(description='−', tooltip='Reduce horizontal spacing', layout=widgets.Layout(width='45px'))
    larger = widgets.Button(description='+', tooltip='Increase horizontal spacing', layout=widgets.Layout(width='45px'))
    reset = widgets.Button(description='1×', tooltip='Reset horizontal zoom', layout=widgets.Layout(width='50px'))
    chart = widgets.HTML(layout=widgets.Layout(width='100%'))

    def redraw(change=None):
        smaller.disabled = zoom.value <= zoom.min
        larger.disabled = zoom.value >= zoom.max
        chart.value = event_chart_markup(result, events, first.value, count.value, zoom.value)

    smaller.on_click(lambda _: setattr(zoom, 'value', max(zoom.min, zoom.value - .5)))
    larger.on_click(lambda _: setattr(zoom, 'value', min(zoom.max, zoom.value + .5)))
    reset.on_click(lambda _: setattr(zoom, 'value', 1.0))
    for control in (first, count, zoom):
        control.observe(redraw, names='value')
    redraw()
    return widgets.VBox([
        widgets.HBox([smaller, zoom, larger, reset], layout=widgets.Layout(flex_flow='row wrap')),
        widgets.HBox([first, count], layout=widgets.Layout(flex_flow='row wrap')),
        chart,
    ], layout=widgets.Layout(width='100%'))


def render_observations(result, first_session=1, session_count=3, timeline_zoom=2.0, interactive=True):
    import pandas as pd
    import matplotlib.pyplot as plt
    from matplotlib.ticker import MaxNLocator
    from IPython.display import display, Markdown, HTML

    if type(first_session) is not int or first_session < 1 or type(session_count) is not int or session_count < 1:
        raise ValueError('First session and sessions per view must be positive integers.')
    if type(timeline_zoom) not in (int, float) or not .5 <= timeline_zoom <= 5:
        raise ValueError('Zoom must be a number between 0.5 and 5.')

    def table(rows):
        frame = pd.DataFrame(rows)
        display(frame.astype(object).where(frame.notna(), 'Unavailable'))

    controls = None
    display(Markdown('### Signals'))
    if not result['signals']:
        print('No explicit signals recorded for this selection.')
    else:
        table(result['signal_summary'])
        if len(result['run_summary']) == 1:
            table([{key: row.get(key) for key in ('utc', 'sessionId', 'eventName', 'elapsedSeconds')}
                   for row in result['signals']])

    # Gameplay publishers use metric records, not SignalChannel. Display their
    # observed events too, without reclassifying them as explicit signals.
    gameplay_names = {'room.entered', 'room.completed', 'room.exit.blocked', 'combat.started',
                      'combat.ended', 'combat.aborted', 'card.played', 'damage.received',
                      'reward.chosen', 'path.chosen', 'player.died'}
    events = [row for row in result['events']
              if row.get('eventKind') == 'signal' or row['eventName'] in gameplay_names]
    if events:
        display(Markdown('**Gameplay events and explicit signals**'))
        print('Blue: recorded gameplay events. Orange: explicit signals. Profiles and recorder bookkeeping are omitted.')
        print('Timeline joins recorded session time and removes gaps between sessions. Time spent inside an open session, including pauses, is retained.')
        if interactive:
            controls = interactive_event_chart(result, events, first_session, session_count, timeline_zoom)
            display(controls)
        else:
            display(HTML(event_chart_markup(result, events, first_session, session_count, timeline_zoom)))
    else:
        print('No gameplay events or explicit signals recorded for this selection.')

    display(Markdown('### Decision times'))
    print('Seconds of actionable choice time; recorder pause exclusions apply. Means and medians use confirmed decisions only.')
    if not result['decisions']:
        print('No decision timing recorded for this selection.')
        return controls
    table(result['decision_summary'])
    if len(result['run_summary']) == 1:
        table([{key: row[key] for key in ('context', 'outcome', 'seconds', 'selectedId')}
               for row in result['decisions']])
    measured = [row for row in result['decision_summary'] if row['confirmed']]
    if measured:
        fig, ax = plt.subplots(figsize=(9, 3.5))
        positions = list(range(len(measured)))
        ax.bar([x - .2 for x in positions], [row['meanSeconds'] for row in measured], width=.38, label='Mean', color='#3563ad')
        ax.bar([x + .2 for x in positions], [row['medianSeconds'] for row in measured], width=.38, label='Median', color='#167d8d')
        ax.set_xticks(positions, [row['context'] for row in measured])
        ax.set_ylabel('Seconds')
        ax.set_title('Confirmed decision times')
        ax.legend()
        plt.tight_layout()
        plt.show()
    return controls
