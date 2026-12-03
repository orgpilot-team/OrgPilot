"""Verify the stored Team observations against the registered reference queries."""

import importlib.util
import json
import re
import sqlite3
import unittest
from collections import Counter
from decimal import Decimal
from pathlib import Path


SCRIPT = Path(__file__).resolve().parents[1] / 'extract-dashboard-reference.py'
SPEC = importlib.util.spec_from_file_location('extract_dashboard_reference', SCRIPT)
REFERENCE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(REFERENCE)

TEAM_COUNTS = {'T_ENT': 5, 'T_DIG': 4, 'T_WH': 6, 'T_SHP': 4, 'T_RSP': 6, 'T_CMP': 5, 'T_MKT': 3}
WINDOWS = {'Day': 'day', 'History': 'history', 'Rolling7': 'rolling7',
           'Rolling30': 'rolling30', 'MonthToDate': 'month-to-date'}
LATE_DATE = '2026-09-26'
LATE_SOURCES = {'tickets', 'ticket_events', 'csat'}


class TeamDashboardReferenceTests(unittest.TestCase):
    def test_scoped_fixture_matches_registered_sql_at_every_cutoff(self):
        fixture = json.loads(REFERENCE.SCOPED_FIXTURE.read_bytes())
        root = json.loads(REFERENCE.FIXTURE.read_bytes())
        calendar = [{'d': row.pop('date'), **row} for row in
                    REFERENCE.read_rows(REFERENCE.DATASET / 'calendar' / 'calendar_days.csv')]
        registered = {row['kpi_id']: row for row in
                      REFERENCE.read_rows(REFERENCE.CONFIG / 'kpi_dictionary.csv')
                      if row['entity_id'] in TEAM_COUNTS and not row['dim']}
        generated = {key: value for key, value in fixture['definitions'].items() if value['scopeId'] in TEAM_COUNTS}
        self.assertEqual(Counter(row['entity_id'] for row in registered.values()), TEAM_COUNTS)
        self.assertEqual(generated.keys(), registered.keys())
        self.assertEqual(fixture['warningRevision'],
                         {'metricId': 'K_RSP_FRT_MED', 'effectiveMorning': '2026-10-09', 'warning': 4})

        worker_path = SCRIPT.parents[2] / 'BackgroundWorker' / 'Modules' / 'Kpi' / 'Persistence' / 'BaselineKpiSql.cs'
        worker = worker_path.read_text(encoding='utf-8-sig').split('IReadOnlyDictionary<string, BaselineTranslation> Previous')[0]
        semantics = {
            key: (set(re.findall(r'"([a-z_]+)"', dependencies)), WINDOWS[window])
            for key, dependencies, window in re.findall(
                r'\["(K_[A-Z0-9_]+)"\]\s*=\s*new\((?:(?!\["K_).)*?\[([^\[\]]*)\], KpiWindow\.(\w+)\)',
                worker, re.DOTALL)
        }
        sources = {key: value[2] for key, value in REFERENCE.UNIT_METRICS.items()}
        sources.update({key: value[1] for key, value in REFERENCE.TEAM_METRICS.items()})

        for key, definition in generated.items():
            dictionary = registered[key]
            dependency_set, window = semantics[key]
            self.assertEqual(set(sources.get(key, REFERENCE.TASK_FACT)), dependency_set, key)
            self.assertEqual(definition['window'], window, key)
            self.assertEqual((definition['scopeId'], definition['name'], definition['unit'],
                              definition['direction'], definition['rule']),
                             (dictionary['entity_id'], dictionary['name_fa'], dictionary['unit'],
                              int(dictionary['direction']), dictionary['rule']), key)
            for field in ('target', 'warn', 'crit'):
                self.assertEqual(definition[field], float(dictionary[field]) if dictionary[field] else None, key)

        latest = {row['date']: row['values'] for row in fixture['history']}
        mismatches = []
        checked = 0
        inactive = 0
        for snapshot in [*root['snapshots'], root['beforeArrival']]:
            cutoff = next(int(row['day_idx']) for row in calendar if row['d'] == snapshot['dataCutoff'])
            overrides = {row['date']: row['values'] for row in fixture['historyOverrides'].get(snapshot['snapshotId'], [])}
            db = sqlite3.connect(':memory:')
            try:
                REFERENCE.load_reference(db, calendar, cutoff, REFERENCE.SCOPED_SOURCES, REFERENCE.SCOPED_SOURCE_DATES)
                for key, definition in registered.items():
                    sql = definition['sql']
                    raw = dict(db.execute(sql))
                    precision_match = re.search(r',\s*(\d+)\)\s+value\b', sql, re.IGNORECASE)
                    precision = int(precision_match[1]) if precision_match else 0
                    for day in latest:
                        if day > snapshot['referenceDate']:
                            break
                        values = overrides.get(day, latest[day])
                        actual = values.get(key)
                        if definition['entity_id'] == 'T_MKT' and day < '2026-10-05':
                            if key in values:
                                mismatches.append((key, day, snapshot['snapshotId'], 'inactive', actual))
                            inactive += 1
                            continue
                        value = raw.get(day)
                        if day == LATE_DATE and snapshot['dataCutoff'] == LATE_DATE and semantics[key][0] & LATE_SOURCES:
                            expected = 'missing-source'
                        elif value is None:
                            expected = 'not-computable'
                        else:
                            expected = f'{Decimal(str(value)):.{precision}f}'
                        if actual != expected:
                            mismatches.append((key, day, snapshot['snapshotId'], expected, actual))
                        checked += 1
            finally:
                db.close()

        self.assertFalse(mismatches, '\n'.join(
            f'{kpi} on {day} ({snapshot}): expected {expected}, got {actual}'
            for kpi, day, snapshot, expected, actual in mismatches))
        print(f'Checked {checked} active Team observations and {inactive} pre-activation exclusions.')

    def test_source_availability_uses_the_full_registered_window(self):
        def result(window, iso, month_day, value=12):
            return REFERENCE.available_observation(
                value, 2, {'d': iso, 'day_in_month': str(month_day)}, window, ('source',),
                {'source': {LATE_DATE}})

        self.assertEqual(result('day', LATE_DATE, 5), 'missing-source')
        self.assertEqual(result('day', '2026-09-27', 6, 0), '0.00')
        self.assertEqual(result('rolling7', '2026-10-02', 11), 'missing-source')
        self.assertEqual(result('rolling7', '2026-10-03', 12), '12.00')
        self.assertEqual(result('rolling30', '2026-10-25', 3), 'missing-source')
        self.assertEqual(result('rolling30', '2026-10-26', 4), '12.00')
        self.assertEqual(result('month-to-date', '2026-10-22', 31), 'missing-source')
        self.assertEqual(result('month-to-date', '2026-10-23', 1, -3.25), '-3.25')
        self.assertEqual(result('history', '2026-10-26', 4, None), 'missing-source')
        self.assertEqual(result('day', '2026-09-27', 6, None), 'not-computable')

    def test_registered_cost_query_distinguishes_zero_leads_from_zero_cost(self):
        sql = next(definition['sql'] for definition in REFERENCE.read_rows(REFERENCE.CONFIG / 'kpi_dictionary.csv')
                   if definition['kpi_id'] == 'K_DIG_CPL_7D')
        db = sqlite3.connect(':memory:')
        try:
            db.executescript("""
                CREATE TABLE cal(d);
                CREATE TABLE mkt_daily(date, spend_toman, leads);
                INSERT INTO cal VALUES ('2026-09-26'), ('2026-09-27'), ('2026-10-04');
                INSERT INTO mkt_daily VALUES ('2026-09-26', 400000, 0), ('2026-09-27', 600000, 2),
                                             ('2026-10-04', 0, 3);
            """)
            self.assertEqual(dict(db.execute(sql)), {'2026-09-26': None, '2026-09-27': 500, '2026-10-04': 0})
        finally:
            db.close()


if __name__ == '__main__':
    unittest.main()
