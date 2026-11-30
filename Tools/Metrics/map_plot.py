"""Offline map: topology, room names and observed state colors."""
import matplotlib.pyplot as plt
from matplotlib.lines import Line2D
from navigation_analysis import room_display_states

COLORS=dict(completed='#167d8d',visited='#3563ad',unvisited='#d5dbe5',spawn='#f2c14e',death='#d1495b',combat_won='#7b4ab0',treasure='#d77d25')


def plot_run_map(result,show_unvisited=False):
    if not result['maps'] or len({(r['gameVersion'],r['runId']) for r in result['maps']})>1: return None
    snapshot=max(result['maps'],key=lambda row:(row['utc'],row['sequence']))
    nodes={row['roomId']:row for row in result['map_nodes'] if row['mapId']==snapshot['mapId'] and row['sessionId']==snapshot['sessionId']}
    states=room_display_states(result)
    opened_treasures={row['subjectId'] for row in result['events']
                      if row.get('eventKind')!='signal' and row['eventName']=='room.completed'
                      and row.get('context')=='treasure_discovered'}
    spawns={row['roomId'] for row in result['room_visits'] if row.get('arrivalKind')=='spawn'}
    shown=set(nodes) if show_unvisited else set(nodes)&set(states)
    fig,ax=plt.subplots(figsize=(11,7));drawn=set()
    for edge in result['map_edges']:
        if edge['mapId']!=snapshot['mapId'] or edge['sessionId']!=snapshot['sessionId']: continue
        pair=frozenset((edge['source'],edge['target']))
        if pair in drawn or not pair<=shown: continue
        drawn.add(pair);a,b=nodes[edge['source']],nodes[edge['target']]
        ax.plot([a['x'],b['x']],[a['z'],b['z']],color='#cbd5e1',lw=1.5,zorder=1)
    for room in sorted(shown):
        node=nodes[room];state=states.get(room,'unvisited')
        if room in opened_treasures and node.get('hasTreasure') and state not in ('death','combat_won'):
            state='treasure'
        ax.scatter(node['x'],node['z'],s=270,color=COLORS[state],
                   edgecolors=COLORS['spawn'] if room in spawns and state!='spawn' else 'white',linewidths=2,zorder=3)
        ax.annotate(room,(node['x'],node['z']),xytext=(0,13),textcoords='offset points',ha='center',fontsize=8)
    ax.set_aspect('equal',adjustable='datalim');ax.margins(.15);ax.set_axis_off()
    labels=[('completed','Completed'),('visited','Visited'),('unvisited','Unvisited'),('spawn','Spawn'),('death','Death'),('combat_won','Combat won'),('treasure','Treasure opened')]
    handles=[Line2D([],[],marker='o',linestyle='',color=COLORS[state],label=label) for state,label in labels]
    ax.legend(handles=handles,loc='best',ncol=2,fontsize=9)
    plt.tight_layout()
    return fig
