import importlib.util
import unittest
from datetime import datetime
from pathlib import Path


SCRIPT = Path(__file__).resolve().parents[1] / 'extract-workflow-reference.py'
SPEC = importlib.util.spec_from_file_location('workflow_reference', SCRIPT)
reference = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(reference)


class WorkflowReferenceTests(unittest.TestCase):
    def test_registered_thresholds_include_adverse_equality(self):
        files, _ = reference.load_inputs()
        definitions = {row['kpi_id']: row for row in reference.read_csv(files['config/kpi_dictionary.csv'])}
        ranges = {
            'K_WF1_SLA': (90, 82, 70), 'K_WF2_SLA': (90, 80, 70), 'K_WF3_SLA_7D': (65, 50, 40),
            'K_WH_PICK_MED': (4, 5, 8), 'K_WH_PICK_12H_PCT': (95, 85, 70),
        }
        for kpi_id, (target, warn, crit) in ranges.items():
            with self.subTest(kpi=kpi_id):
                unit = 'hours' if kpi_id == 'K_WH_PICK_MED' else 'percent'
                direction = int(definitions[kpi_id]['direction'])
                values = [(warn + direction * 0.01, 'normal'), (warn, 'warning'),
                          (crit + direction * 0.01, 'warning'), (crit, 'critical'), (None, 'unknown')]
                for value, expected in values:
                    result = reference.kpi_result(definitions, kpi_id, reference.measure(value), unit)
                    self.assertEqual((result['target'], result['warning'], result['critical']), (target, warn, crit))
                    self.assertEqual(result['severity'], expected)

    def test_stage_policy_retains_adverse_evidence_and_unknown(self):
        clear = {'kind': 'clear'}
        unassessed = {'kind': 'unassessed'}
        detected = {'kind': 'detected'}
        self.assertEqual(reference.stage_severity(clear, []), 'normal')
        self.assertEqual(reference.stage_severity(unassessed, [{'severity': 'normal'}]), 'unknown')
        self.assertEqual(reference.stage_severity(clear, [{'severity': 'unknown'}]), 'unknown')
        self.assertEqual(reference.stage_severity(unassessed, [{'severity': 'warning'}]), 'warning')
        self.assertEqual(reference.stage_severity(detected, [{'severity': 'unknown'}]), 'warning')
        self.assertEqual(reference.stage_severity(detected, [{'severity': 'warning'}, {'severity': 'critical'}]),
                         'critical')

    def test_promised_delivery_boundary_and_missing_promise(self):
        rule = {'from_event': 'handed_over', 'to_event': 'delivered'}
        case = {'handed_over_at': '2026-09-26 09:00:00', 'delivered_at': '2026-09-26 14:00:00',
                'promised_by': '2026-09-26 14:00:00', 'cancelled_at': None}
        cases = [case, {**case, 'promised_by': '2026-09-26 13:59:59'}, {**case, 'promised_by': None},
                 {**case, 'delivered_at': None, 'promised_by': '2026-09-26 15:00:00'},
                 {**case, 'delivered_at': None, 'promised_by': '2026-09-26 14:59:59'}]
        result = reference.case_stage_counts(cases, 'WF1', rule, 'WF1.4', {'kind': 'order-promise'},
                                             datetime.fromisoformat('2026-09-26 15:00:00'))
        self.assertEqual(result, reference.StageCounts(
            durations_hours=[5, 5, 5], eligible=2, within_sla=1, opened=2, overdue=1, missing_completed_promises=True))

    def test_abandonment_at_fourteen_days_excludes_case_from_active_backlog(self):
        rule = {'from_event': 'first_contact', 'to_event': 'qualified'}
        lead = {'first_contact_at': '2026-09-12 12:00:00', 'qualified_at': None, 'closed_at': None, 'proposal_at': None}
        recently_contacted = {**lead, 'first_contact_at': '2026-09-12 12:00:01'}
        already_closed = {**lead, 'closed_at': '2026-09-15 12:00:00'}
        result = reference.case_stage_counts([lead, recently_contacted, already_closed], 'WF3', rule, 'WF3.2',
                                             {'kind': 'fixed-hours', 'hours': 72},
                                             datetime.fromisoformat('2026-09-26 12:00:00'))
        self.assertEqual(result, reference.StageCounts(opened=1, overdue=1, abandoned=1))
        self.assertEqual(reference.assess_bottleneck(False, False, False)['kind'], 'unassessed')

    def test_bypass_and_unresolved_reopen_are_not_known_inspection_backlog(self):
        rule = {'from_event': 'first_response', 'to_event': 'inspected'}
        bypass = {'first_response_at': '2026-09-24 12:00:00', 'inspected_at': None,
                  'resolved_at': '2026-09-25 12:00:00', 'reopened': None, 'last_reopened_at': None}
        reopened = {**bypass, 'reopened': 1, 'last_reopened_at': '2026-09-26 08:00:00'}
        cutoff = datetime.fromisoformat('2026-09-26 12:00:00')
        deadline = {'kind': 'fixed-hours', 'hours': 36}
        resolved = reference.case_stage_counts([bypass], 'WF2', rule, 'WF2.2', deadline, cutoff)
        ambiguous = reference.case_stage_counts([reopened], 'WF2', rule, 'WF2.2', deadline, cutoff)
        self.assertEqual(resolved, reference.StageCounts())
        self.assertEqual(ambiguous, reference.StageCounts(incomplete_open=True))
        self.assertIsNone(reference.observed_count(0, reference.PARTIAL)['value'])

    def test_bottleneck_counts_distinguish_unknown_zero_and_partial(self):
        def stage(kind, applicability='applicable'):
            return {'participation': 'required', 'applicability': applicability, 'bottleneck': {'kind': kind}}
        self.assertEqual(reference.bottleneck_count([stage('clear')]), reference.measure(0))
        self.assertEqual(reference.bottleneck_count([stage('unassessed')])['availability'], reference.MISSING)
        self.assertEqual(reference.bottleneck_count([stage('detected'), stage('unassessed')]),
                         reference.measure(1, reference.PARTIAL))
        self.assertEqual(reference.bottleneck_count([stage('clear'), stage('unassessed', reference.NA)]),
                         reference.measure(0))


if __name__ == '__main__':
    unittest.main()
