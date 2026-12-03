"""Regenerate the Dashboard fixtures from the read-only Arka dataset."""

import csv
import json
import re
import sqlite3
import sys
from collections import Counter
from datetime import date, datetime, timedelta
from hashlib import sha256
from pathlib import Path
from statistics import median


WEB_APP = Path(__file__).resolve().parents[1]
DATASET = WEB_APP.parents[1] / 'docs' / 'arka_dataset'
FIXTURE = WEB_APP / 'src' / 'features' / 'dashboard' / 'fixtures' / 'reference-data.json'
SCOPED_FIXTURE = FIXTURE.with_name('scoped-reference-data.json')
WORKLOAD_FIXTURE = FIXTURE.with_name('team-workload-reference-data.json')
CONFIG = DATASET / 'config'
REFERENCE_DAY = 90
SNAPSHOT_DAYS = (1, 7, 45, 61, 65, 66, 67, 74, 75, REFERENCE_DAY)
MISSING_DAY = 66
ARRIVAL_DAY = 67
LATE_SOURCE_METRICS = {
    'tickets': 'K_ORG_FRT_MED',
    'ticket_events': 'K_ORG_FRT_MED',
    'csat': 'K_ORG_CSAT',
}
SOURCE_DATES = {
    'orders': 'created_at',
    'order_events': 'at',
    'tickets': 'created_at',
    'ticket_events': 'at',
    'csat': 'answered_at',
    'crm_leads': 'created_at',
    'crm_lead_events': 'at',
}
SOURCES = {
    'orders': ('order_id',),
    'order_events': ('order_id', 'event', 'at'),
    'tickets': ('ticket_id',),
    'ticket_events': ('ticket_id', 'event', 'at'),
    'csat': ('ticket_id', 'answered_at'),
    'crm_leads': ('lead_id',),
    'crm_lead_events': ('lead_id', 'event', 'at'),
}
ALIASES = {'event_time': 'at', 'create_time': 'created_at'}
METRICS = {
    'K_ORG_NET_REV': 1,
    'K_ORG_REV_MTD_ATTAIN': 1,
    'K_ORG_ORDERS': 0,
    'K_ORG_ONTIME': 1,
    'K_ORG_CSAT': 2,
    'K_ORG_FRT_MED': 2,
}
OBSERVATION_METRICS = {'K_ORG_ONTIME', 'K_ORG_CSAT', 'K_ORG_FRT_MED'}
UNIT_METRICS = {
    'K_SAL_B2C_REV': (1, 'day', ('orders', 'order_events')),
    'K_SAL_CONV': (2, 'day', ('orders', 'web_sessions')),
    'K_SAL_PAYFAIL': (2, 'day', ('orders', 'order_events')),
    'K_OPS_ONTIME': (1, 'day', ('orders', 'order_events')),
    'K_OPS_PICK_MED': (2, 'day', ('orders', 'order_events')),
    'K_SUP_FRT_MED': (2, 'day', ('tickets', 'ticket_events')),
    'K_SUP_CSAT': (2, 'day', ('csat',)),
    'K_SUP_TICKETS': (0, 'day', ('tickets',)),
    'K_SUP_BACKLOG': (0, 'history', ('tickets', 'ticket_events')),
}
ORDER_FACT = ('orders', 'order_events')
LEAD_FACT = ('crm_leads', 'crm_lead_events')
TICKET_FACT = ('tickets', 'ticket_events')
TASK_FACT = ('tasks', 'task_events')
MARKETING = ('mkt_daily',)
# Dependencies and windows follow the registered Worker translations in BaselineKpiSql.
TEAM_METRICS = {
    'K_ENT_FC_SLA': ('day', LEAD_FACT),
    'K_ENT_WINRATE_30D': ('rolling30', LEAD_FACT),
    'K_ENT_PIPELINE': ('history', LEAD_FACT),
    'K_ENT_CONTRACT_MTD': ('month-to-date', LEAD_FACT),
    'K_DIG_LEADS': ('day', MARKETING),
    'K_DIG_CPL_7D': ('rolling7', MARKETING),
    'K_DIG_SPEND': ('day', MARKETING),
    'K_WH_PICK_MED': ('day', ORDER_FACT),
    'K_WH_PICK_12H_PCT': ('day', ORDER_FACT),
    'K_WH_BACKLOG': ('history', ORDER_FACT),
    'K_WH_DAMAGE_RATE': ('day', (*ORDER_FACT, 'tickets')),
    'K_WH_INSPECT_MED': ('day', TICKET_FACT),
    'K_SHP_HANDOVER_MED': ('day', ORDER_FACT),
    'K_SHP_ONTIME': ('day', ORDER_FACT),
    'K_SHP_DELIV_DAYS_MED': ('day', ORDER_FACT),
    'K_RSP_FRT_MED': ('day', TICKET_FACT),
    'K_RSP_FRT_2H_PCT': ('day', TICKET_FACT),
    'K_RSP_TICKETS': ('day', ('tickets',)),
    'K_RSP_BACKLOG': ('history', TICKET_FACT),
    'K_RSP_CSAT': ('day', ('csat', 'tickets')),
    'K_CMP_RES_48H_PCT': ('day', TICKET_FACT),
    'K_CMP_RES_MED': ('day', TICKET_FACT),
    'K_CMP_TICKETS': ('day', ('tickets',)),
    'K_CMP_BACKLOG': ('history', TICKET_FACT),
    'K_MKT_ORDERS': ('day', ('orders',)),
    'K_MKT_REV': ('day', ORDER_FACT),
}
SCOPED_SOURCES = {
    **SOURCES,
    'web_sessions': ('date', 'channel'),
    'mkt_daily': ('date', 'source'),
    'tasks': ('task_id',),
    'task_events': ('task_id', 'event', 'at'),
}
SCOPED_SOURCE_DATES = {
    **SOURCE_DATES, 'web_sessions': 'date', 'mkt_daily': 'date', 'tasks': 'created_at', 'task_events': 'at',
}
WORKLOAD_COLUMNS = {
    'tasks': 'task_id team_id owner_id created_at due_date title_fa blocker_fa'.split(),
    'task_events': 'task_id event at'.split(),
}


def read_rows(path):
    with path.open(encoding='utf-8-sig', newline='') as file:
        yield from csv.DictReader(file)


def load_table(db, name, rows):
    fields = tuple(rows[0])
    columns = ', '.join(f'"{field}"' for field in fields)
    placeholders = ', '.join('?' for _ in fields)
    db.execute(f'CREATE TABLE {name} ({columns})')
    db.executemany(f'INSERT INTO {name} VALUES ({placeholders})',
                   ([row[field] for field in fields] for row in rows))


def source_path(source, drop):
    return DATASET / 'drops' / f'day_{drop:03}' / f'{source}.csv'


def canonical_facts(key_fields, cutoff_date, date_field, drops):
    rows = {}
    conflicts = set()
    for drop, records in drops:
        for raw in records:
            row = {ALIASES.get(field, field): value or None for field, value in raw.items()}
            assert row[date_field][:10] <= cutoff_date
            key = tuple(row[field] for field in key_fields)
            if key in rows and rows[key][0] != row:
                conflicts.add(key)
            rows.setdefault(key, (row, drop))
    return [item for key, item in rows.items() if key not in conflicts], conflicts


def facts(source, key_fields, cutoff_day, cutoff_date, date_fields):
    drops = ((drop, read_rows(path)) for drop in range(cutoff_day + 1)
             if (path := source_path(source, drop)).is_file())
    rows, _ = canonical_facts(key_fields, cutoff_date, date_fields[source], drops)
    return [{**row, 'drop_day': drop} if source == 'crm_lead_events' else row for row, drop in rows]


class Median:
    def __init__(self):
        self.values = []

    def step(self, value):
        if value is not None:
            self.values.append(value)

    def finalize(self):
        return median(self.values) if self.values else None


def load_reference(db, calendar, cutoff_day, sources, date_fields, missing_days=None):
    cutoff_date = calendar[cutoff_day - 1]['d']
    db.create_aggregate('median', 1, Median)
    load_table(db, 'cal', calendar[:cutoff_day])
    load_table(db, 'monthly_targets', list(read_rows(CONFIG / 'monthly_targets.csv')))
    for source, key in sources.items():
        rows = facts(source, key, cutoff_day, cutoff_date, date_fields)
        load_table(db, source, rows)
        if missing_days is not None and source in missing_days:
            missing_days[source].difference_update(row[date_fields[source]][:10] for row in rows)
    db.executescript((CONFIG / 'reference_views.sql').read_text(encoding='utf-8-sig'))


def reference_results(calendar, definitions, cutoff_day, reference_day):
    reference = date.fromisoformat(calendar[reference_day - 1]['d'])

    db = sqlite3.connect(':memory:')
    try:
        load_reference(db, calendar, cutoff_day, SOURCES, SOURCE_DATES)
        queries = {key: dict(db.execute(definitions[key]['sql'])) for key in METRICS}

        past_days = [(reference - timedelta(weeks=week)).isoformat() for week in range(1, 5)]
        available_days = {row['d'] for row in calendar[:reference_day] if row['is_holiday'] == '0'}
        order_values = [queries['K_ORG_ORDERS'][day] for day in past_days if day in available_days]
        on_time, delivered = db.execute('''SELECT SUM(delivered_at <= promised_by), COUNT(*)
            FROM order_fact WHERE date(delivered_at) = ?''', (reference.isoformat(),)).fetchone()
        responses, = db.execute('SELECT COUNT(*) FROM csat WHERE date(answered_at) = ?',
                                (reference.isoformat(),)).fetchone()
    finally:
        db.close()

    support = {
        'orderBaseline': median(order_values) if order_values else None,
        'onTime': on_time,
        'delivered': delivered,
        'responses': responses,
    }

    rows = []
    missing_date = calendar[MISSING_DAY - 1]['d']
    for day in calendar[:reference_day]:
        iso = day['d']
        values = {}
        missing = {}
        for key, precision in METRICS.items():
            value = queries[key].get(iso)
            if iso == missing_date and cutoff_day < ARRIVAL_DAY and key in LATE_SOURCE_METRICS.values():
                value = None
                missing[key] = 'missing-source'
            elif value is None:
                has_undefined_target_ratio = key == 'K_ORG_REV_MTD_ATTAIN' and iso in queries[key]
                missing[key] = 'not-computable' if key in OBSERVATION_METRICS or has_undefined_target_ratio else 'unavailable'
            values[key] = None if value is None else f'{value:.{precision}f}'
        row = {'date': iso, 'values': values}
        if missing:
            row['missing'] = missing
        rows.append(row)
    if reference_day == MISSING_DAY and cutoff_day < ARRIVAL_DAY:
        support['responses'] = None
    return rows, support


def build_fixture():
    calendar = [{'d': row.pop('date'), **row} for row in
                read_rows(DATASET / 'calendar' / 'calendar_days.csv') if int(row['day_idx']) <= REFERENCE_DAY]
    definitions = {row['kpi_id']: row for row in read_rows(CONFIG / 'kpi_dictionary.csv')}
    thresholds = {}
    for key in METRICS:
        definition = definitions[key]
        thresholds[key] = {
            'unit': definition['unit'],
            'direction': int(definition['direction']),
            'rule': definition['rule'],
            **{field: float(definition[field]) if definition[field] else None
               for field in ('target', 'warn', 'crit')},
        }
    units = [row['unit_id'] for row in read_rows(DATASET / 'org' / 'units.csv') if row['parent_id'] == 'ORG']
    teams = list(read_rows(DATASET / 'org' / 'teams.csv'))
    marketplace = next(row for row in teams if row['team_id'] == 'T_MKT')
    history, latest_support = reference_results(calendar, definitions, REFERENCE_DAY, REFERENCE_DAY)
    assert list(history[-1]['values'].values()) == ['748.8', '92.8', '456', '89.0', '4.29', '2.52']
    assert tuple(latest_support.values()) == (457, 398, 447, 24)
    baseline_by_date = {row['date']: row for row in history}

    missing_date = calendar[MISSING_DAY - 1]['d']
    arrival_date = calendar[ARRIVAL_DAY - 1]['d']
    for source in LATE_SOURCE_METRICS:
        assert not source_path(source, MISSING_DAY).is_file()
        assert any(row[SOURCE_DATES[source]][:10] == missing_date
                   for row in read_rows(source_path(source, ARRIVAL_DAY)))

    before_arrival = reference_results(calendar, definitions, MISSING_DAY, MISSING_DAY)
    at_arrival = reference_results(calendar, definitions, ARRIVAL_DAY, MISSING_DAY)
    revision_cutoff = ARRIVAL_DAY
    revised = at_arrival
    for cutoff_day in range(ARRIVAL_DAY + 1, REFERENCE_DAY + 1):
        candidate = reference_results(calendar, definitions, cutoff_day, MISSING_DAY)
        if candidate != revised:
            revision_cutoff, revised = cutoff_day, candidate

    def snapshot(day, cutoff_day, results=None):
        reference = calendar[day - 1]
        reference_date = reference['d']
        cutoff_date = calendar[cutoff_day - 1]['d']
        rows, support = results if results is not None else reference_results(calendar, definitions, cutoff_day, day)

        return {
            'referenceDate': reference_date,
            'dataCutoff': cutoff_date,
            'revisionMorning': (date.fromisoformat(cutoff_date) + timedelta(days=1)).isoformat(),
            'snapshotId': f'arka-reference-{day:03}-{cutoff_day:03}',
            'support': support,
            'unitIds': units,
            'activeTeamIds': [row['team_id'] for row in teams if row['effective_from_date'] <= reference_date],
            'monthDay': int(reference['day_in_month']),
            'historyOverrides': [row for row in rows if row != baseline_by_date[row['date']]],
        }

    pinned_results = {MISSING_DAY: (revision_cutoff, revised), REFERENCE_DAY: (REFERENCE_DAY, (history, latest_support))}
    snapshots = []
    for day in SNAPSHOT_DAYS:
        cutoff_day, results = pinned_results.get(day, (day, None))
        snapshots.append(snapshot(day, cutoff_day, results))

    corrected = next(item for item in snapshots if item['referenceDate'] == missing_date)
    before_values = before_arrival[0][-1]['values']
    revised_values = revised[0][-1]['values']
    summary = 'داده‌های دیررس تیکت‌ها، رویدادهای تیکت و رضایت مشتری دریافت شدند.'
    if revised_values['K_ORG_REV_MTD_ATTAIN'] != at_arrival[0][-1]['values']['K_ORG_REV_MTD_ATTAIN']:
        summary += ' سپس اصلاح مبلغ قرارداد، تحقق هدف درآمد را تغییر داد.'
    corrected['correction'] = {
        'arrivalDate': arrival_date,
        'summary': summary,
        'metricIds': [key for key in METRICS if before_values[key] != revised_values[key]],
    }

    return {
        'marketplaceStart': marketplace['effective_from_date'],
        'thresholds': thresholds,
        'history': history,
        'snapshots': snapshots,
        'beforeArrival': snapshot(MISSING_DAY, MISSING_DAY, before_arrival),
    }


def window_start(window, day):
    if window == 'history':
        return date.min
    lookback = {'day': 0, 'rolling7': 6, 'rolling30': 29}
    days = int(day['day_in_month']) - 1 if window == 'month-to-date' else lookback[window]
    return date.fromisoformat(day['d']) - timedelta(days=days)


def available_observation(value, precision, day, window, inputs, missing_days):
    start = window_start(window, day).isoformat()
    if any(start <= missing <= day['d'] for source in inputs for missing in missing_days.get(source, ())):
        return 'missing-source'
    return 'not-computable' if value is None else f'{value:.{precision}f}'


def scoped_history(calendar, definitions, metrics, starts, reference_date, cutoff_date):
    reference_days = [row for row in calendar if row['d'] <= reference_date]
    cutoff_day = next(i for i, row in enumerate(calendar, 1) if row['d'] == cutoff_date)
    dependencies = {source for _, _, inputs in metrics.values() for source in inputs}
    missing_days = {}
    for source in dependencies:
        missing = {row['d'] for row in reference_days if not source_path(source, int(row['day_idx'])).is_file()}
        if missing:
            missing_days[source] = missing

    db = sqlite3.connect(':memory:')
    try:
        load_reference(db, calendar, cutoff_day, SCOPED_SOURCES, SCOPED_SOURCE_DATES, missing_days)
        queries = {kpi: dict(db.execute(definitions[kpi]['sql'])) for kpi in metrics}
    finally:
        db.close()

    rows = []
    for day in reference_days:
        values = {}
        for kpi, (precision, window, inputs) in metrics.items():
            if day['d'] >= starts.get(definitions[kpi]['entity_id'], ''):
                values[kpi] = available_observation(queries[kpi].get(day['d']), precision, day, window, inputs,
                                                    missing_days)
        rows.append({'date': day['d'], 'values': values})
    return rows


def registered_precision(sql):
    match = re.search(r',\s*(\d+)\)\s+value\b', sql, re.IGNORECASE)
    if match:
        return int(match[1])
    assert re.search(r'\b(?:COUNT\([^)]*\)|SUM\(leads\))\s+value\b', sql, re.IGNORECASE), 'Unknown KPI precision'
    return 0  # The unrounded COUNT and SUM(leads) queries return integers.


def response_warning_revision(calendar, definitions, teams):
    entries = json.loads((DATASET / 'manager_inputs' / 'scripted_inputs.json').read_bytes())
    profile = json.loads((WEB_APP.parents[1] / 'deploy' / 'replay-command-grants.json').read_bytes())
    grants = {grant['inputId']: grant for grant in profile['grants']}
    inputs = {entry['input_id']: entry for entry in entries}
    marketplace = teams['T_MKT']
    org_grant = grants['IN05']
    assert org_grant['day'] == inputs['IN05']['day'] == int(marketplace['effective_from_day'])
    assert inputs['IN05']['date'] == marketplace['effective_from_date']
    assert (org_grant['organization']['team'], org_grant['organization']['unit'],
            org_grant['organization']['manager']) == ('T_MKT', marketplace['unit_id'], marketplace['supervisor_id'])

    entry, grant = inputs['IN06'], grants['IN06']
    warning = grant['warning']
    kpi = warning['kpiId']
    definition = definitions[kpi]
    assert entry['day'] == grant['day'] and entry['manager_id'] == grant['actor']
    assert entry['type'] == grant['kind'] == 'threshold_change'
    assert entry['date'] == calendar[entry['day'] - 1]['d']
    assert kpi == 'K_RSP_FRT_MED' and warning['entityId'] == definition['entity_id']
    assert teams[warning['entityId']]['unit_id'] == grant['scope']
    assert float(definition['warn']) == warning['previous']
    return {
        'metricId': kpi,
        'effectiveMorning': (date.fromisoformat(entry['date']) + timedelta(days=1)).isoformat(),
        'warning': warning['value'],
    }


def build_scoped_fixture(root):
    calendar = [{'d': row.pop('date'), **row} for row in read_rows(DATASET / 'calendar' / 'calendar_days.csv')]
    definitions = {row['kpi_id']: row for row in read_rows(CONFIG / 'kpi_dictionary.csv')}
    teams = {row['team_id']: row for row in read_rows(DATASET / 'org' / 'teams.csv')}
    starts = {key: team['effective_from_date'] for key, team in teams.items()}
    registered = {kpi for kpi, definition in definitions.items()
                  if definition['entity_id'] in teams and not definition['dim']}
    team_windows = {**TEAM_METRICS, **{f'K_TASK_OVERDUE_{team}': ('history', TASK_FACT) for team in teams}}
    assert registered == team_windows.keys(), 'Team fixture coverage differs from the scalar KPI register'
    metrics = {**UNIT_METRICS, **{
        kpi: (registered_precision(definitions[kpi]['sql']), *team_windows[kpi])
        for kpi in definitions if kpi in registered
    }}
    scoped_definitions = {}
    for kpi, (_, window, _) in metrics.items():
        definition = definitions[kpi]
        assert not definition['dim']
        scoped_definitions[kpi] = {
            'scopeId': definition['entity_id'], 'name': definition['name_fa'], 'unit': definition['unit'],
            'window': window, 'direction': int(definition['direction']), 'rule': definition['rule'],
            **{field: float(definition[field]) if definition[field] else None for field in ('target', 'warn', 'crit')},
        }

    latest = root['snapshots'][-1]
    history = scoped_history(calendar, definitions, metrics, starts, latest['referenceDate'], latest['dataCutoff'])
    latest_by_date = {row['date']: row for row in history}
    overrides = {}
    for snapshot in [*root['snapshots'][:-1], root['beforeArrival']]:
        rows = scoped_history(calendar, definitions, metrics, starts, snapshot['referenceDate'], snapshot['dataCutoff'])
        overrides[snapshot['snapshotId']] = [row for row in rows if row != latest_by_date[row['date']]]

    return {
        'definitions': scoped_definitions,
        'warningRevision': response_warning_revision(calendar, definitions, teams),
        'organization': [
            *[{'id': row['unit_id'], 'parentId': row['parent_id'], 'name': row['name_fa'], 'acceptsChildren': True}
              for row in read_rows(DATASET / 'org' / 'units.csv') if row['parent_id']],
            *[{'id': row['team_id'], 'parentId': row['unit_id'], 'name': row['name_fa'], 'acceptsChildren': False,
               'effectiveFrom': row['effective_from_date']}
              for row in teams.values()],
        ],
        'holidays': [row['d'] for row in calendar if row['is_holiday'] == '1' and row['d'] <= latest['referenceDate']],
        'history': history,
        'historyOverrides': overrides,
    }


def read_workload_drop(path, source, expected, business_date):
    with path.open(encoding='utf-8-sig', newline='') as file:
        reader = csv.DictReader(file, strict=True)
        if reader.fieldnames != WORKLOAD_COLUMNS[source]:
            raise ValueError('Invalid workload source columns')
        rows = list(reader)
    if type(expected) is not int or len(rows) != expected:
        raise ValueError('Invalid workload source row count')
    date_field = SCOPED_SOURCE_DATES[source]
    required = [field for field in WORKLOAD_COLUMNS[source] if field != 'blocker_fa']
    for row in rows:
        if None in row or None in row.values() or not all(row[field] and row[field].strip() for field in required):
            raise ValueError('Invalid workload source row')
        timestamp = row[date_field]
        parsed = datetime.fromisoformat(timestamp)
        if len(timestamp) != 19 or parsed.isoformat(sep=' ') != timestamp or timestamp[:10] > business_date:
            raise ValueError('Invalid workload source timestamp')
        if source == 'tasks' and date.fromisoformat(row['due_date']).isoformat() != row['due_date']:
            raise ValueError('Invalid workload source due date')
    return rows


def complete_workload_facts(calendar, cutoff_date):
    drops = {source: [] for source in TASK_FACT}
    missing = {source: [] for source in TASK_FACT}
    for day in calendar:
        business_date = day['d']
        if business_date > cutoff_date:
            break
        drop = int(day['day_idx'])
        try:
            manifest = json.loads(source_path('tasks', drop).with_name('manifest.json').read_bytes())
            if (not isinstance(manifest, dict) or manifest.get('drop_day') != drop or
                    manifest.get('date') != business_date or not isinstance(manifest.get('files'), dict)):
                return None
            for source in TASK_FACT:
                path = source_path(source, drop)
                expected = manifest['files'].get(path.name)
                if expected is not None and (type(expected) is not int or expected < 0):
                    return None
                if not path.is_file():
                    missing[source].append((drop, business_date, expected))
                    continue
                drops[source].append((drop, read_workload_drop(path, source, expected, business_date)))
        except (OSError, ValueError, csv.Error):
            return None

    facts_by_source = {}
    for source in TASK_FACT:
        date_field = SCOPED_SOURCE_DATES[source]
        canonical, conflicts = canonical_facts(SCOPED_SOURCES[source], cutoff_date, date_field, drops[source])
        if conflicts:
            return None
        # A later drop can restore a missing source when it supplies the expected dated records.
        for drop, missing_date, expected in missing[source]:
            arrivals = sum(row[date_field][:10] == missing_date and actual_drop > drop
                           for row, actual_drop in canonical)
            if arrivals < max(expected or 0, 1):
                return None
        facts_by_source[source] = [row for row, _ in canonical]
    return facts_by_source


def open_workload_counts(tasks, task_events, cutoff):
    last_done = {}
    for event in task_events:
        if event['event'] == 'done':
            key = event['task_id']
            last_done[key] = max(last_done.get(key, ''), event['at'])
    return Counter((row['team_id'], row['owner_id']) for row in tasks
                   if row['created_at'][:10] <= cutoff and
                   (row['task_id'] not in last_done or last_done[row['task_id']][:10] > cutoff))


def workload_organization():
    org = DATASET / 'org'
    teams = list(read_rows(org / 'teams.csv'))
    staff = list(read_rows(org / 'staff.csv'))
    managers = {row['manager_id']: row for row in read_rows(org / 'managers.csv')}
    grants = {row['manager_id']: row['individual_level_data_team'] for row in read_rows(org / 'access_matrix.csv')}
    if len({team['team_id'] for team in teams}) != len(teams):
        raise ValueError('Ambiguous effective team supervisors')

    supervisors = {}
    for team in teams:
        scope, manager_id = team['team_id'], team['supervisor_id']
        manager = managers.get(manager_id)
        if manager and manager['scope_entity'] == scope and grants.get(manager_id) == scope:
            supervisors[scope] = (manager_id, max(int(manager['effective_from_day']), int(team['effective_from_day'])))
    return teams, staff, supervisors


def effective_workload_staff(teams, staff, day):
    active = {team['team_id'] for team in teams if int(team['effective_from_day']) <= day}
    roster = {}
    for row in staff:
        member_id, team_id = row['staff_id'], row['team_id']
        if (team_id in active and int(row['effective_from_day']) <= day and
                (not row['effective_to_day'] or day <= int(row['effective_to_day']))):
            if member_id in roster:
                raise ValueError('Conflicting effective staff memberships')
            roster[member_id] = row
    return roster


def workload_snapshot(calendar, organization, snapshot, current_day):
    teams, staff, supervisors = organization
    day_numbers = {row['d']: int(row['day_idx']) for row in calendar}
    reference_day = day_numbers[snapshot['referenceDate']]
    cutoff = snapshot['dataCutoff']
    current_roster = effective_workload_staff(teams, staff, current_day)
    reference_roster = effective_workload_staff(teams, staff, reference_day)
    cutoff_roster = effective_workload_staff(teams, staff, day_numbers[cutoff])
    facts_by_source = complete_workload_facts(calendar, cutoff)
    counts = None if facts_by_source is None else open_workload_counts(**facts_by_source, cutoff=cutoff)

    workloads = {}
    for scope, (_, from_day) in sorted(supervisors.items()):
        if from_day > reference_day:
            continue
        members = sorted(member_id for member_id, row in reference_roster.items() if row['team_id'] == scope)
        cutoff_members = sorted(member_id for member_id, row in cutoff_roster.items() if row['team_id'] == scope)
        # A transfer or departure can change access. Withhold the distribution when membership cannot be pinned.
        if (counts is None or members != cutoff_members or
                any(reference_roster[member] != cutoff_roster[member] or
                    reference_roster[member] != current_roster.get(member) for member in members)):
            workloads[scope] = None
            continue
        workloads[scope] = [{'member_id': member, 'open_tasks': counts[scope, member]} for member in members]
    return {**{field: snapshot[field] for field in ('snapshotId', 'referenceDate', 'dataCutoff', 'revisionMorning')},
            'workloads': workloads}


def baseline_organization_versions():
    # Match SnapshotInputReferences.OrganizationHash for LF and CRLF dataset checkouts.
    filenames = ('units.csv', 'teams.csv', 'managers.csv', 'staff.csv', 'access_matrix.csv')
    files = [(DATASET / 'org' / name).read_bytes().replace(b'\r\n', b'\n') for name in filenames]
    versions = []
    for newline in (b'\n', b'\r\n'):
        contents = [file.replace(b'\n', newline) for file in files]
        references = [{'Sha256': sha256(file).hexdigest(), 'Size': len(file)} for file in contents]
        versions.append(sha256(json.dumps(references, separators=(',', ':')).encode()).hexdigest())
    return versions


def build_workload_fixture(root):
    calendar = [{'d': row.pop('date'), **row} for row in read_rows(DATASET / 'calendar' / 'calendar_days.csv')]
    organization = workload_organization()
    latest = root['snapshots'][-1]
    current_day = next(int(row['day_idx']) for row in calendar if row['d'] == latest['dataCutoff'])
    return {
        'organizationVersions': baseline_organization_versions(),
        'supervisors': {team: manager_id for team, (manager_id, from_day) in sorted(organization[2].items())
                        if from_day <= current_day},
        'snapshots': [workload_snapshot(calendar, organization, snapshot, current_day)
                      for snapshot in [*root['snapshots'], root['beforeArrival']]],
    }


def main():
    options = set(sys.argv[1:])
    if options - {'--check', '--scoped', '--workload'} or {'--scoped', '--workload'} <= options:
        raise SystemExit('Usage: python extract-dashboard-reference.py [--scoped | --workload] [--check]')
    if '--workload' in options:
        fixture = build_workload_fixture(json.loads(FIXTURE.read_bytes()))
        path = WORKLOAD_FIXTURE
    elif '--scoped' in options:
        fixture = build_scoped_fixture(json.loads(FIXTURE.read_bytes()))
        path = SCOPED_FIXTURE
    else:
        fixture = build_fixture()
        path = FIXTURE
    contents = (json.dumps(fixture, indent=2, ensure_ascii=False) + '\n').encode('utf-8')
    coverage = (f'{len(fixture["snapshots"])} workload snapshots' if path == WORKLOAD_FIXTURE
                else f'{len(fixture["history"])} history days')
    if '--check' in options:
        if path.read_bytes() != contents:
            raise SystemExit(f'{path.name} differs from the reference dataset.')
        print(f'Verified {path.name} with {coverage}.')
    else:
        path.write_bytes(contents)
        print(f'Saved {path.name} with {coverage}.')


if __name__ == '__main__':
    main()
