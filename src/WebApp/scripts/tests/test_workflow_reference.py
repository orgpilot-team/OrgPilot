import importlib.util
import json
import unittest
from contextlib import closing
from datetime import datetime
from pathlib import Path


SCRIPT = Path(__file__).resolve().parents[1] / 'extract-workflow-reference.py'
SPEC = importlib.util.spec_from_file_location('workflow_reference', SCRIPT)
reference = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(reference)


class WorkflowReferenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        fixture = json.loads(reference.FIXTURE.read_text(encoding='utf-8'))
        cls.snapshots = fixture['snapshots']
        cls.day70 = next(pin for pin in cls.snapshots if pin['snapshot']['observationDate'] == '2026-09-30')
        cls.day90 = cls.snapshots[-1]
        cls.record_populations = json.loads(reference.RECORD_FIXTURE.read_text(encoding='utf-8'))['populations']

    def test_supporting_records_match_the_four_pinned_groups_and_allowlisted_fields(self):
        expected = [
            (self.day70, 'WF1.1', 'K_SAL_PAYFAIL', 'failed-attempt', 14, 14),
            (self.day70, 'WF1.2', 'WF1.2:daily:late', 'late', 333, 333),
            (self.day90, 'WF2.3', 'WF2.3:reopened:reopened', 'reopened', 2, 1),
            (self.day90, 'WF3.2', 'WF3.2:closing:abandoned', 'abandoned', 1612, 5),
        ]
        self.assertEqual(len(self.record_populations), len(expected))
        references = set()
        for projection, (pin, stage, result, group, total, delivered) in zip(self.record_populations, expected):
            selection = projection['selection']
            population = pin['results'][result]['populationId']
            self.assertEqual(selection, {
                'snapshotId': pin['snapshot']['id'], 'workflowId': stage.split('.')[0], 'stageId': stage,
                'resultId': result, 'populationId': population, 'groupId': group,
            })
            self.assertEqual(pin['populations'][population]['groups'][group]['value'], total)
            self.assertEqual(projection['aggregateCount'], total)
            self.assertEqual(projection['projectionCoverage'], 'full-group' if delivered == total else 'demo-sample')
            self.assertEqual(len(projection['rows']), delivered)
            cutoff = datetime.fromisoformat(pin['snapshot']['eventCutoffExclusive'])
            for row in projection['rows']:
                self.assertLessEqual(set(row), {
                    'rowRef', 'kind', 'events', 'outcomeCode', 'contribution', 'durationHours', 'dueAt',
                })
                self.assertRegex(row['rowRef'], r'^wcr-[a-f0-9]{32}$')
                self.assertNotIn(row['rowRef'], references)
                references.add(row['rowRef'])
                for event in row['events']:
                    self.assertEqual(set(event), {'code', 'at'})
                    self.assertLess(datetime.fromisoformat(event['at']), cutoff)

    def test_supporting_records_preserve_observed_events_and_the_abandonment_boundary(self):
        payments, picks, complaints, leads = (projection['rows'] for projection in self.record_populations)
        numerator = self.day70['populations']['K_SAL_PAYFAIL']['groups']
        for outcome in ('failed-then-paid', 'cancelled-unpaid', 'continuation-unverified', 'other-observed-payment'):
            self.assertEqual(sum(row['outcomeCode'] == outcome for row in payments), numerator[outcome]['value'])
        for payment in payments:
            self.assertEqual(payment['contribution'], 'numerator')
            self.assertIn('payment_failed', {event['code'] for event in payment['events']})

        for pick in picks:
            paid, picked = pick['events']
            self.assertEqual((paid['code'], picked['code']), ('paid', 'picked'))
            duration = datetime.fromisoformat(picked['at']) - datetime.fromisoformat(paid['at'])
            self.assertGreater(reference.hours(duration), 12)
            self.assertAlmostEqual(pick['durationHours'], reference.hours(duration), places=5)

        for complaint in complaints:
            resolved, reopened = complaint['events']
            self.assertEqual((resolved['code'], reopened['code']), ('resolved', 'reopened'))
            self.assertLessEqual(datetime.fromisoformat(resolved['at']), datetime.fromisoformat(reopened['at']))

        cutoff = datetime.fromisoformat(self.day90['snapshot']['eventCutoffExclusive'])
        for lead in leads:
            contact, = lead['events']
            self.assertEqual(contact['code'], 'first_contact')
            reached = datetime.fromisoformat(lead['dueAt'])
            self.assertLess(reached, cutoff)
            self.assertEqual((reached - datetime.fromisoformat(contact['at'])).days, 14)

    def test_registered_thresholds_include_adverse_equality(self):
        for direction, warn, crit in ((1, 82, 70), (-1, 5, 8)):
            for value, expected in ((warn + direction * 0.01, 'normal'), (warn, 'warning'),
                                    (crit + direction * 0.01, 'warning'), (crit, 'critical'), (None, 'unknown')):
                self.assertEqual(reference.threshold_severity(value, warn, crit, direction), expected)

    def test_official_results_match_the_registered_sql_at_every_pin(self):
        files, _ = reference.load_inputs()
        calendar = {int(row['day_idx']): row for row in reference.read_csv(files['calendar/calendar_days.csv'])}
        definitions = {row['kpi_id']: row for row in reference.read_csv(files['config/kpi_dictionary.csv'])}
        records, gaps, _ = reference.load_drops()
        self.assertEqual(len(self.snapshots), len(reference.PINS))
        compared = 0
        for (day, drop), selection in zip(reference.PINS, self.snapshots):
            observation = calendar[day]['date']
            self.assertEqual(selection['snapshot']['observationDate'], observation)
            self.assertEqual(selection['snapshot']['sourceArrivalCutoff']['throughDate'], calendar[drop]['date'])
            with closing(reference.sqlite3.connect(':memory:')) as db:
                reference.load_reference(db, records, gaps, files, calendar, observation, drop)
                for kpi in reference.OFFICIAL_BASIS:
                    spec = definitions[kpi]
                    registered = {row[1] if spec['dim'] else None: row[-1]
                                  for row in db.execute(spec['sql']) if row[0] == observation}
                    results = [result for result in selection['results'].values() if result['metricId'] == kpi]
                    for result in results:
                        with self.subTest(day=day, drop=drop, kpi=kpi):
                            reading = result['reading']
                            population = selection['populations'][result['populationId']]
                            if reading['kind'] == 'count':
                                observation_value = population['groups'][reading['groupId']]
                            else:
                                observation_value = reading['observation']
                            self.assertEqual(population['scopeId'], spec['entity_id'])
                            if observation_value['availability'] == 'missing':
                                self.assertIsNone(observation_value['value'])
                                self.assertEqual(population['coverage']['status'], 'unknown')
                                continue
                            dimension = result.get('dimension', {}).get('value')
                            self.assertEqual(observation_value['value'], registered.get(dimension))
                            compared += 1
        self.assertGreater(compared, len(self.snapshots) * len(reference.OFFICIAL_BASIS))

    def test_promised_deadline_and_completed_stage_before_cancellation(self):
        rule = {'from_event': 'handed_over', 'to_event': 'delivered'}
        case = {'handed_over_at': '2026-09-26 09:00:00', 'delivered_at': '2026-09-26 14:00:00',
                'promised_by': '2026-09-26 14:00:00', 'cancelled_at': '2026-09-26 14:30:00'}
        cases = [case, {**case, 'promised_by': '2026-09-26 13:59:59'}, {**case, 'promised_by': None},
                 {**case, 'delivered_at': None, 'cancelled_at': None, 'promised_by': '2026-09-26 15:00:00'},
                 {**case, 'delivered_at': None, 'cancelled_at': None, 'promised_by': '2026-09-26 14:59:59'}]
        result = reference.case_stage_counts(cases, 'WF1', rule, 'WF1.4', {'kind': 'order-promise'},
                                             datetime.fromisoformat('2026-09-26 15:00:00'))
        self.assertEqual(result.durations, [5, 5, 5])
        self.assertEqual(result.daily['eligible'], 2)
        self.assertEqual(result.daily['within-sla'], 1)
        self.assertEqual(result.daily['missing-promise'], 1)
        self.assertEqual(result.closing, {'open': 2, 'overdue': 1})

    def test_abandonment_boundary_and_observed_progression(self):
        rule = {'from_event': 'first_contact', 'to_event': 'qualified'}
        lead = {'first_contact_at': '2026-09-12 12:00:00', 'qualified_at': None, 'closed_at': None, 'proposal_at': None}
        cases = [lead, {**lead, 'first_contact_at': '2026-09-12 12:00:01'},
                 {**lead, 'closed_at': '2026-09-15 12:00:00'},
                 {**lead, 'qualified_at': '2026-09-26 12:00:01'}]
        deadline = {'kind': 'fixed-hours', 'hours': 72}
        exact = reference.case_stage_counts(cases, 'WF3', rule, 'WF3.2', deadline,
                                            datetime.fromisoformat('2026-09-26 12:00:00'))
        self.assertEqual(exact.closing, {'open': 3, 'overdue': 3})
        after = reference.case_stage_counts(cases, 'WF3', rule, 'WF3.2', deadline,
                                            datetime.fromisoformat('2026-09-26 12:00:02'))
        self.assertEqual(after.closing, {'abandoned': 2, 'historical-abandonment': 1})
        self.assertEqual(after.daily['progress-after-abandonment'], 1)

    def test_reopening_preserves_the_prior_resolution(self):
        rule = {'from_event': 'inspected', 'to_event': 'resolved'}
        case = {'first_response_at': '2026-09-25 12:00:00', 'inspected_at': '2026-09-25 13:00:00',
                'resolved_at': '2026-09-26 07:00:00', 'last_reopened_at': '2026-09-26 08:00:00'}
        bypass = {**case, 'inspected_at': None, 'last_reopened_at': None}
        result = reference.case_stage_counts([case, bypass], 'WF2', rule, 'WF2.3', {'kind': 'fixed-hours', 'hours': 24},
                                             datetime.fromisoformat('2026-09-27 00:00:00'))
        self.assertEqual(result.durations, [18])
        self.assertEqual(result.daily['within-sla'], 1)
        self.assertEqual(result.daily['reopened'], 1)
        self.assertNotIn('incomplete-chain', result.daily)
        self.assertFalse(result.closing.get('open'))
        self.assertEqual(result.closing['reopened-pending'], 1)

    def test_day_70_payment_pick_and_response_populations(self):
        populations = self.day70['populations']
        def figure(population, group):
            return populations[population]['groups'][group]['value']
        self.assertEqual((figure('K_SAL_PAYFAIL', 'failed-attempt'), figure('K_SAL_PAYFAIL', 'eligible')), (14, 411))
        payment_outcomes = ('failed-then-paid', 'cancelled-unpaid', 'continuation-unverified', 'other-observed-payment')
        self.assertEqual(sum(figure('K_SAL_PAYFAIL', outcome) for outcome in payment_outcomes), 14)
        self.assertEqual(figure('WF1.1:closing', 'failed-unpaid'), 1088)
        self.assertIsNone(figure('WF1.1:closing', 'open'))
        self.assertIsNone(figure('WF1.1:closing', 'overdue'))
        self.assertEqual(figure('WF1.2:daily', 'within-sla'), 185)
        self.assertEqual(figure('WF1.2:daily', 'late'), 333)
        opening = figure('WF1.2:opening', 'opening')
        entries = figure('WF1.2:entered', 'entered')
        picks = figure('WF1.2:daily', 'completed')
        cancellations = figure('WF1.2:cancelled', 'cancelled')
        self.assertEqual((opening, entries, picks, cancellations), (320, 397, 518, 11))
        self.assertEqual(opening + entries - picks - cancellations, figure('WF1.2:closing', 'open'))
        self.assertEqual((figure('WF2.1:daily', 'within-sla'), figure('WF2.1:daily', 'eligible')), (0, 28))
        self.assertEqual((figure('WF2.2:daily', 'within-sla'), figure('WF2.3:daily', 'within-sla')), (18, 21))
        self.assertIsNone(figure('WF2.2:closing', 'open'))
        self.assertEqual(populations['WF2.3:reopened']['period']['basis'], 'reopened-after-observed-resolution')

    def test_day_90_timing_business_severity_and_bottleneck_are_independent(self):
        results = self.day90['results']
        groups = self.day90['populations']['K_SHP_ONTIME']['groups']
        self.assertEqual((groups['within-sla']['value'], groups['eligible']['value']), (398, 447))
        city = next(result for result in results.values()
                    if result['metricId'] == 'K_SHP_ONTIME_BY_CITY' and result['evaluation']['severity'] == 'critical')
        groups = self.day90['populations'][city['populationId']]['groups']
        self.assertEqual((groups['within-sla']['value'], groups['eligible']['value']), (43, 91))
        delivery = self.day90['workflows'][0]['stages'][3]
        self.assertEqual(delivery['health']['severity'], 'warning')
        self.assertEqual(delivery['health']['evidenceRefs'], ['WF1.4:elapsed-median', 'K_SHP_ONTIME'])
        timing = results['WF3.4:elapsed-median']
        self.assertAlmostEqual(timing['reading']['observation']['value'], 440.09, places=2)
        self.assertEqual(timing['evaluation']['severity'], 'warning')
        self.assertEqual(timing['evaluation']['targetDeviation']['relation'], 'above')
        self.assertEqual(results['WF3.4:sla']['reading']['observation']['value'], 100)
        self.assertEqual(results['WF3.4:sla']['evaluation']['severity'], 'undefined')
        self.assertEqual(results['K_ENT_WINRATE_30D']['evaluation']['severity'], 'warning')
        self.assertEqual(self.day90['workflows'][2]['stages'][3]['bottlenecks'][0]['outcome'], 'detected')

    def test_pinned_stage_severity_and_bottleneck_inputs(self):
        # Tuples give stage severity, Slow and the confirmed overdue count. None means unavailable.
        cases = {
            'WF1.1': (('normal', False, None), ('normal', False, None)),
            'WF1.2': (('critical', True, 0), ('normal', False, 0)),
            'WF1.3': (('normal', False, 0), ('normal', False, 0)),
            'WF1.4': (('warning', True, 13), ('warning', True, 68)),
            'WF1.5': (('undefined', None, None), ('undefined', None, None)),
            'WF2.1': (('warning', True, 2), ('warning', True, 0)),
            'WF2.2': (('normal', False, None), ('normal', False, None)),
            'WF2.3': (('warning', True, None), ('normal', False, None)),
            'WF3.1': (('normal', False, 0), ('normal', False, 1)),
            'WF3.2': (('normal', False, 134), ('normal', False, 113)),
            'WF3.3': (('warning', True, 4), ('normal', False, 1)),
            'WF3.4': (('normal', False, 0), ('warning', True, 0)),
        }
        for day_index, pin in enumerate((self.day70, self.day90)):
            for workflow in pin['workflows']:
                for stage in workflow['stages']:
                    stage_id = stage['id']
                    with self.subTest(day=pin['snapshot']['observationDate'], stage=stage_id):
                        severity, slow, overdue = cases[stage_id][day_index]
                        self.assertEqual(stage['health']['severity'], severity)
                        assessment, = stage['bottlenecks']
                        if stage_id == 'WF1.5':
                            self.assertEqual(stage['health']['evidenceRefs'], [])
                            self.assertEqual(assessment['outcome'], 'not-applicable')
                            self.assertNotIn(f'{stage_id}:sla', pin['results'])
                            continue
                        has_overdue = None if overdue is None else overdue > 0
                        self.assertEqual(assessment['conditions'], {'slow': slow, 'hasOverdue': has_overdue})
                        outcome = 'detected' if slow or has_overdue else 'unknown' if overdue is None else 'not-detected'
                        self.assertEqual(assessment['outcome'], outcome)
                        self.assertEqual(assessment['evidenceRefs'],
                                         [f'{stage_id}:elapsed-median', f'{stage_id}:closing:overdue'])
                        closing = pin['populations'][f'{stage_id}:closing']
                        self.assertEqual(closing['groups']['overdue']['value'], overdue)
                        self.assertEqual(assessment['period'], closing['period'])
        self.assertEqual(self.day90['results']['WF3.2:sla']['reading']['observation']['value'], 100)

    def test_partial_overdue_count_requires_positive_evidence(self):
        aggregate = reference.Aggregate()
        stage = 'WF2.3'
        aggregate.results[f'{stage}:elapsed-median'] = {'evaluation': {'severity': 'unknown'}}
        closing = {'period': reference.day_window('2026-10-20', 'test'), 'groups': {}}
        aggregate.populations[f'{stage}:closing'] = closing
        closing['groups']['overdue'] = reference.measure(2, reference.PARTIAL)
        detected = reference.stage_bottleneck(aggregate, stage)
        self.assertEqual(detected['outcome'], 'detected')
        self.assertEqual(detected['coverage']['status'], 'partial')
        self.assertEqual(detected['conditions'], {'slow': None, 'hasOverdue': True})
        aggregate.results[f'{stage}:elapsed-median']['evaluation']['severity'] = 'normal'
        detected = reference.stage_bottleneck(aggregate, stage)
        self.assertEqual(detected['outcome'], 'detected')
        self.assertEqual(detected['coverage']['status'], 'partial')
        closing['groups']['overdue'] = reference.measure(0, reference.PARTIAL)
        self.assertEqual(reference.stage_bottleneck(aggregate, stage)['outcome'], 'unknown')

    def test_missing_primary_observation_does_not_hide_adverse_evidence(self):
        aggregate = reference.Aggregate()
        stage = 'WF1.2'
        inputs = ['K_WH_PICK_MED', 'K_WH_PICK_12H_PCT', 'K_WH_BACKLOG', 'stage.overdue']
        rows = [{'resultId': metric, 'relation': 'direct'} for metric in inputs]
        for metric, severity in zip(inputs, ('unknown', 'warning', 'normal', 'undefined')):
            aggregate.definitions[metric] = {'rule': {'kind': 'threshold' if metric != 'stage.overdue'
                                                      else 'informational'}}
            aggregate.results[metric] = {'metricId': metric, 'evaluation': {'severity': severity}}
        self.assertEqual(reference.stage_health(aggregate, stage, rows)['severity'], 'warning')
        aggregate.results['K_WH_BACKLOG']['evaluation']['severity'] = 'critical'
        self.assertEqual(reference.stage_health(aggregate, stage, rows)['severity'], 'critical')
        aggregate.results['K_WH_BACKLOG']['evaluation']['severity'] = 'normal'
        aggregate.results['K_WH_PICK_12H_PCT']['evaluation']['severity'] = 'normal'
        self.assertEqual(reference.stage_health(aggregate, stage, rows)['severity'], 'unknown')


if __name__ == '__main__':
    unittest.main()
