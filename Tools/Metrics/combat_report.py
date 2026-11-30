"""Presentation of recorded profiles and the three core combat measurements."""
from metrics_analysis import run_key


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


def render_observations(result):
    import pandas as pd
    import matplotlib.pyplot as plt
    from matplotlib.ticker import MaxNLocator
    from IPython.display import display, Markdown

    def table(rows):
        frame = pd.DataFrame(rows)
        display(frame.astype(object).where(frame.notna(), 'Unavailable'))

    display(Markdown('### Signals'))
    if not result['signals']:
        print('No SignalChannel events recorded for this selection.')
    else:
        table(result['signal_summary'])
        counts = {}
        for row in result['signal_summary']:
            counts[row['eventName']] = counts.get(row['eventName'], 0) + row['count']
        fig, ax = plt.subplots(figsize=(9, 3.5))
        ax.barh(list(counts), list(counts.values()), color='#3563ad')
        ax.xaxis.set_major_locator(MaxNLocator(integer=True))
        ax.set_xlabel('Occurrences')
        ax.set_title('Recorded signals')
        plt.tight_layout()
        plt.show()
        if len(result['run_summary']) == 1:
            table([{key: row.get(key) for key in ('utc', 'sessionId', 'eventName', 'elapsedSeconds')}
                   for row in result['signals']])

    display(Markdown('### Decision times'))
    print('Seconds of actionable choice time; recorder pause exclusions apply. Means and medians use confirmed decisions only.')
    if not result['decisions']:
        print('No decision timing recorded for this selection.')
        return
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
