"""Compare the development workload rows with the pinned Backend projection rules."""

import importlib.util
import json
import sqlite3
import tempfile
import unittest
from collections import Counter
from contextlib import closing
from hashlib import sha256
from pathlib import Path
from unittest.mock import patch


SCRIPT = Path(__file__).resolve().parents[1] / 'extract-dashboard-reference.py'
SPEC = importlib.util.spec_from_file_location('extract_dashboard_reference', SCRIPT)
REFERENCE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(REFERENCE)

TEAM_COUNTS = {'T_ENT': 4, 'T_DIG': 3, 'T_WH': 5, 'T_SHP': 4, 'T_RSP': 5, 'T_CMP': 3, 'T_MKT': 2}
Q10_ROWS = [('E08', 1), ('E09', 1), ('E10', 8), ('E11', 0), ('E12', 0)]


def rows_in(workloads):
    return {scope: [(row['member_id'], row['open_tasks']) for row in rows] for scope, rows in workloads.items()}


class TeamWorkloadReferenceTests(unittest.TestCase):
    def setUp(self):
        self.calendar = [{'d': row.pop('date'), **row}
                         for row in REFERENCE.read_rows(REFERENCE.DATASET / 'calendar' / 'calendar_days.csv')]
        self.organization = REFERENCE.workload_organization()

    def projection_oracle(self, reference_date, cutoff):
        day_by_date = {row['d']: int(row['day_idx']) for row in self.calendar}
        day = day_by_date[reference_date]
        teams = {row['team_id'] for row in self.organization[0] if int(row['effective_from_day']) <= day}
        roster = [{'team_id': row['team_id'], 'member_id': row['staff_id']} for row in self.organization[1]
                  if row['team_id'] in teams and int(row['effective_from_day']) <= day <=
                  int(row['effective_to_day'] or 90)]
        with closing(sqlite3.connect(':memory:')) as db:
            for source in REFERENCE.TASK_FACT:
                rows = REFERENCE.facts(source, REFERENCE.SCOPED_SOURCES[source], day_by_date[cutoff],
                                       cutoff, REFERENCE.SCOPED_SOURCE_DATES)
                REFERENCE.load_table(db, source, rows)
            REFERENCE.load_table(db, 'roster', roster)
            db.executescript((REFERENCE.CONFIG / 'reference_views.sql').read_text(encoding='utf-8-sig'))
            rows = db.execute("""
                WITH open_counts AS (
                    SELECT team_id, owner_id, count(*) AS n FROM task_fact
                    WHERE date(created_at) <= ? AND (done_at IS NULL OR date(done_at) > ?)
                    GROUP BY team_id, owner_id
                )
                SELECT s.team_id, s.member_id, coalesce(o.n, 0)
                FROM roster s LEFT JOIN open_counts o ON o.team_id = s.team_id AND o.owner_id = s.member_id
                ORDER BY s.team_id, s.member_id
                """, [cutoff, cutoff]).fetchall()
        return {team: [(member, count) for scope, member, count in rows if scope == team] for team in sorted(teams)}

    def test_every_selectable_snapshot_matches_the_roster_and_task_projection(self):
        fixture = json.loads(REFERENCE.WORKLOAD_FIXTURE.read_bytes())
        root = json.loads(REFERENCE.FIXTURE.read_bytes())
        snapshots = [*root['snapshots'], root['beforeArrival']]
        self.assertEqual(fixture, REFERENCE.build_workload_fixture(root))
        self.assertEqual(len(fixture['snapshots']), len(snapshots))
        for expected, actual in zip(snapshots, fixture['snapshots'], strict=True):
            metadata = {key: actual[key] for key in ('snapshotId', 'referenceDate', 'dataCutoff', 'revisionMorning')}
            self.assertEqual(metadata, {key: expected[key] for key in metadata})
            oracle = self.projection_oracle(actual['referenceDate'], actual['dataCutoff'])
            self.assertEqual(rows_in(actual['workloads']), oracle)
            for scope, rows in actual['workloads'].items():
                self.assertEqual(len(rows), TEAM_COUNTS[scope])
                self.assertTrue(all(set(row) == {'member_id', 'open_tasks'} for row in rows))
        latest = fixture['snapshots'][-2]['workloads']
        self.assertEqual(Counter({team: len(rows) for team, rows in latest.items()}), TEAM_COUNTS)
        self.assertEqual(sum(len(rows) for rows in latest.values()), 26)

    def test_q10_matches_q11_warehouse_total_without_adding_a_snapshot(self):
        cutoff = '2026-10-12'
        snapshot = {'snapshotId': 'q10-check', 'referenceDate': cutoff, 'dataCutoff': cutoff,
                    'revisionMorning': '2026-10-13'}
        result = REFERENCE.workload_snapshot(self.calendar, self.organization, snapshot, 90)
        warehouse = rows_in(result['workloads'])['T_WH']
        self.assertEqual(warehouse, Q10_ROWS)
        self.assertEqual(warehouse, self.projection_oracle(cutoff, cutoff)['T_WH'])
        self.assertEqual(sum(count for _, count in warehouse), 10)
        fixture = json.loads(REFERENCE.WORKLOAD_FIXTURE.read_bytes())
        self.assertTrue(all(row['referenceDate'] != cutoff for row in fixture['snapshots']))

    def test_missing_late_invalid_and_conflicting_facts_do_not_become_false_zero_counts(self):
        dates = ['2026-07-23', '2026-07-24', '2026-07-25']
        calendar = [{'d': day, 'day_idx': str(index)} for index, day in enumerate(dates, 1)]
        with tempfile.TemporaryDirectory() as root:
            def source_path(source, drop):
                return Path(root) / str(drop) / f'{source}.csv'

            def write_drop(index, files, expected_events):
                parent = source_path('tasks', index).parent
                parent.mkdir(exist_ok=True)
                for source, rows in files.items():
                    source_path(source, index).write_text(
                        ','.join(REFERENCE.WORKLOAD_COLUMNS[source]) + '\n' + ''.join(rows), encoding='utf-8')
                manifest = {'drop_day': index, 'date': dates[index - 1],
                            'files': {'tasks.csv': len(files['tasks']), 'task_events.csv': expected_events}}
                (parent / 'manifest.json').write_text(json.dumps(manifest), encoding='utf-8')

            task = 'A,T_WH,E08,2026-07-23 00:00:00,2026-07-25,title,\n'
            done = 'A,done,2026-07-23 23:59:59\n'
            write_drop(1, {'tasks': [task, task]}, 1)
            write_drop(2, {'tasks': [], 'task_events': [done]}, 1)
            with patch.object(REFERENCE, 'source_path', source_path):
                self.assertIsNone(REFERENCE.complete_workload_facts(calendar, dates[0]))
                snapshot = {'snapshotId': 'missing-events', 'referenceDate': dates[0], 'dataCutoff': dates[0],
                            'revisionMorning': dates[1]}
                missing = REFERENCE.workload_snapshot(calendar, self.organization, snapshot, 2)
                self.assertIsNone(missing['workloads']['T_WH'])
                complete = REFERENCE.complete_workload_facts(calendar, dates[1])
                self.assertEqual(len(complete['tasks']), 1)
                self.assertEqual(REFERENCE.open_workload_counts(**complete, cutoff=dates[1])['T_WH', 'E08'], 0)

                write_drop(2, {'tasks': [], 'task_events': [done]}, 2)
                self.assertIsNone(REFERENCE.complete_workload_facts(calendar, dates[1]))
                write_drop(2, {'tasks': [], 'task_events': [done]}, 1)
                write_drop(3, {'tasks': [task.replace('E08', 'E09')], 'task_events': []}, 0)
                self.assertIsNone(REFERENCE.complete_workload_facts(calendar, dates[2]))

    def test_changed_roster_fails_closed_on_departure_transfer_and_restatement(self):
        teams = [{'team_id': team, 'effective_from_day': '1'} for team in ('T_A', 'T_B')]
        supervisors = {'T_A': ('M_A', 1), 'T_B': ('M_B', 1)}
        calendar = [{'d': '2026-07-23', 'day_idx': '1'}, {'d': '2026-07-24', 'day_idx': '2'}]
        snapshot = {'snapshotId': 'check', 'referenceDate': '2026-07-23', 'dataCutoff': '2026-07-23',
                    'revisionMorning': '2026-07-24'}
        old_member = {'staff_id': 'A', 'team_id': 'T_A', 'effective_from_day': '1', 'effective_to_day': '1'}
        active = {'staff_id': 'B', 'team_id': 'T_A', 'effective_from_day': '1', 'effective_to_day': ''}
        replacement = {**active, 'staff_id': 'C', 'effective_from_day': '2'}
        with patch.object(REFERENCE, 'complete_workload_facts', return_value={'tasks': [], 'task_events': []}):
            for staff in ([active, old_member], [active, old_member, {**old_member, 'team_id': 'T_B',
                          'effective_from_day': '2', 'effective_to_day': ''}]):
                result = REFERENCE.workload_snapshot(calendar, (teams, staff, supervisors), snapshot, 2)
                self.assertIsNone(result['workloads']['T_A'])
            result = REFERENCE.workload_snapshot(calendar, (teams, [replacement, active], supervisors), snapshot, 2)
            self.assertEqual(result['workloads']['T_A'], [{'member_id': 'B', 'open_tasks': 0}])
            self.assertEqual(result['workloads']['T_B'], [])
            revision = {**snapshot, 'dataCutoff': '2026-07-24', 'revisionMorning': '2026-07-25'}
            result = REFERENCE.workload_snapshot(calendar, (teams, [replacement, active], supervisors), revision, 2)
            self.assertIsNone(result['workloads']['T_A'])

    def test_runtime_can_match_the_backend_baseline_organization_fingerprint(self):
        paths = ('units.csv', 'teams.csv', 'managers.csv', 'staff.csv', 'access_matrix.csv')
        payload = [(REFERENCE.DATASET / 'org' / path).read_bytes() for path in paths]
        references = [{'Sha256': sha256(raw).hexdigest(), 'Size': len(raw)} for raw in payload]
        actual = sha256(json.dumps(references, separators=(',', ':')).encode()).hexdigest()
        fixture = json.loads(REFERENCE.WORKLOAD_FIXTURE.read_bytes())
        self.assertIn(actual, fixture['organizationVersions'])


if __name__ == '__main__':
    unittest.main()
