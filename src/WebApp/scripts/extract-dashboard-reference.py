"""Regenerate the Senior Dashboard aggregate fixture from the read-only Arka dataset."""

import csv
import json
import sqlite3
from datetime import date, timedelta
from pathlib import Path
from statistics import median


WEB_APP = Path(__file__).resolve().parents[1]
DATASET = WEB_APP.parents[1] / 'docs' / 'arka_dataset'
FIXTURE = WEB_APP / 'src' / 'features' / 'dashboard' / 'fixtures' / 'reference-data.json'
CONFIG = DATASET / 'config'
REFERENCE_DAY = 90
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


def facts(source, key_fields):
    rows = {}
    conflicts = set()
    for drop in range(REFERENCE_DAY + 1):
        path = DATASET / 'drops' / f'day_{drop:03}' / f'{source}.csv'
        if not path.is_file():
            continue
        for raw in read_rows(path):
            row = {ALIASES.get(field, field): value or None for field, value in raw.items()}
            key = tuple(row[field] for field in key_fields)
            if key in rows and rows[key][0] != row:
                conflicts.add(key)
            rows.setdefault(key, (row, drop))
    result = []
    for key, (row, drop) in rows.items():
        if key in conflicts:
            continue
        if source == 'crm_lead_events':
            row['drop_day'] = drop
        result.append(row)
    return result


class Median:
    def __init__(self):
        self.values = []

    def step(self, value):
        if value is not None:
            self.values.append(value)

    def finalize(self):
        return median(self.values) if self.values else None


def main():
    db = sqlite3.connect(':memory:')
    db.create_aggregate('median', 1, Median)
    calendar = [{'d': row.pop('date'), **row} for row in
                read_rows(DATASET / 'calendar' / 'calendar_days.csv') if int(row['day_idx']) <= REFERENCE_DAY]
    reference = date.fromisoformat(calendar[-1]['d'])
    load_table(db, 'cal', calendar)
    load_table(db, 'monthly_targets', list(read_rows(CONFIG / 'monthly_targets.csv')))
    for source, key in SOURCES.items():
        load_table(db, source, facts(source, key))
    db.executescript((CONFIG / 'reference_views.sql').read_text(encoding='utf-8-sig'))
    definitions = {row['kpi_id']: row for row in read_rows(CONFIG / 'kpi_dictionary.csv')}
    thresholds = {key: {field: float(definitions[key][field]) if definitions[key][field] else None
                        for field in ('target', 'warn', 'crit')} for key in METRICS}
    queries = {key: dict(db.execute(definitions[key]['sql'])) for key in METRICS}
    rows = []
    for day in calendar:
        iso = day['d']
        values = {}
        for key, precision in METRICS.items():
            value = queries[key].get(iso)
            values[key] = None if value is None else f'{value:.{precision}f}'
        rows.append({'date': iso, 'values': values})
    assert list(rows[-1]['values'].values()) == ['748.8', '92.8', '456', '89.0', '4.29', '2.52']

    past_days = [(reference - timedelta(weeks=week)).isoformat() for week in range(1, 5)]
    available_days = {row['d'] for row in calendar if row['is_holiday'] == '0'}
    order_baseline = median(queries['K_ORG_ORDERS'][day] for day in past_days if day in available_days)
    on_time, delivered = db.execute('''SELECT SUM(delivered_at <= promised_by), COUNT(*)
        FROM order_fact WHERE date(delivered_at) = ?''', (reference.isoformat(),)).fetchone()
    responses, = db.execute('SELECT COUNT(*) FROM csat WHERE date(answered_at) = ?',
                            (reference.isoformat(),)).fetchone()
    assert (order_baseline, on_time, delivered, responses) == (457, 398, 447, 24)
    marketplace = next(row for row in read_rows(DATASET / 'org' / 'teams.csv') if row['team_id'] == 'T_MKT')

    output = {
        'referenceDate': reference.isoformat(), 'marketplaceStart': marketplace['effective_from_date'],
        'thresholds': thresholds,
        'support': {'orderBaseline': order_baseline, 'onTime': on_time, 'delivered': delivered, 'responses': responses},
        'history': rows,
    }
    FIXTURE.write_text(json.dumps(output, indent=2) + '\n', encoding='utf-8', newline='\n')
    print(f'Checked six values and four supporting counts for {reference}. Saved {len(rows)} days of reference results.')


if __name__ == '__main__':
    main()
