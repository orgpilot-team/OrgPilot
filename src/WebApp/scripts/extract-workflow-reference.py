"""Generate the development Workflow Control Room fixture from pinned Arka drops."""

import argparse
import csv
import json
import sqlite3
from collections import defaultdict
from contextlib import closing
from copy import deepcopy
from dataclasses import dataclass, field
from datetime import date, datetime, time, timedelta
from hashlib import sha256
from io import StringIO
from pathlib import Path
from statistics import median


WEB_APP = Path(__file__).resolve().parents[1]
DATASET = WEB_APP.parents[1] / 'docs' / 'arka_dataset'
FIXTURE = WEB_APP / 'src/features/workflow-control/fixtures/workflow-reference-data.json'
# Each pair is (observation day, last input drop). Both revisions of day 66 are intentional.
PINS = ((61, 61), (65, 65), (66, 66), (66, 67), (67, 67), (70, 70), (76, 76), (82, 82), (90, 90))
SOURCES = {
    'orders': ('order_id', 'created_at', 'promised_by'),
    'order_events': ('order_id', 'at', 'event'),
    'tickets': ('ticket_id', 'created_at', 'team_id', 'category', 'order_id'),
    'ticket_events': ('ticket_id', 'at', 'event'),
    'crm_leads': ('lead_id', 'created_at'),
    'crm_lead_events': ('lead_id', 'at', 'event', 'contract_value_toman', 'drop_day'),
}
CASE_SOURCES = {
    'WF1': ('orders', 'order_events'),
    'WF2': ('tickets', 'ticket_events'),
    'WF3': ('crm_leads', 'crm_lead_events'),
}
WORKFLOW_KPIS = {'WF1': 'K_WF1_SLA', 'WF2': 'K_WF2_SLA', 'WF3': 'K_WF3_SLA_7D'}
# ADR-0007 / Doc 15 supply the baseline scopes. The first-contact owner needs a Backend decision.
STAGE_SCOPES = {
    'WF1.1': 'U_SAL', 'WF1.2': 'T_WH', 'WF1.3': 'T_SHP', 'WF1.4': 'T_SHP', 'WF1.5': 'T_RSP',
    'WF2.1': 'T_CMP', 'WF2.2': 'T_WH', 'WF2.3': 'T_CMP',
    'WF3.2': 'T_ENT', 'WF3.3': 'T_ENT', 'WF3.4': 'T_ENT',
}
MATCHING_KPIS = {
    'WF1.2': {'K_WH_PICK_MED': 'median', 'K_WH_PICK_12H_PCT': 'sla'},
    'WF1.3': {'K_SHP_HANDOVER_MED': 'median'},
}
STAGE_POLICY = 'issue-46-provisional-v1'
ALIASES = {'create_time': 'created_at', 'event_time': 'at'}
EVENT_COLUMNS = {'paid': 'paid_at', 'picked': 'picked_at', 'handed_over': 'handed_over_at',
                 'delivered': 'delivered_at', 'first_response': 'first_response_at', 'inspected': 'inspected_at',
                 'resolved': 'resolved_at', 'first_contact': 'first_contact_at', 'qualified': 'qualified_at',
                 'proposal_sent': 'proposal_at', 'won/lost': 'closed_at', 'created_at': 'created_at'}
TERMINAL_COLUMNS = {'WF1': 'cancelled_at', 'WF2': 'resolved_at', 'WF3': 'closed_at'}
MISSING = 'missing'
PARTIAL = 'partial'
NA = 'not-applicable'
EMPTY = 'empty-eligible-population'
AVAILABLE = 'available'

# The same predicates as the registered workflow KPIs, used to expose their numerator and denominator.
SLA_COHORTS = {
    'WF1': """SELECT
        (julianday(paid_at)-julianday(created_at))*24<=1
        AND (julianday(picked_at)-julianday(paid_at))*24<=12
        AND (julianday(handed_over_at)-julianday(picked_at))*24<=6
        AND delivered_at<=promised_by AS ok
        FROM order_fact WHERE date(delivered_at) BETWEEN :start AND :end""",
    'WF2': """SELECT (julianday(resolved_at)-julianday(created_at))*24<=48 AS ok
        FROM ticket_fact WHERE team_id='T_CMP' AND date(resolved_at) BETWEEN :start AND :end""",
    'WF3': """SELECT
        (julianday(first_contact_at)-julianday(created_at))*24<=24
        AND (julianday(proposal_at)-julianday(qualified_at))*24<=120
        AND (julianday(COALESCE(won_at,lost_at))-julianday(proposal_at))*24<=720 AS ok
        FROM lead_fact WHERE date(COALESCE(won_at,lost_at)) BETWEEN :start AND :end""",
}


def read_csv(content):
    return list(csv.DictReader(StringIO(content.decode('utf-8-sig'))))


def input_bytes(path):
    # Git checkouts can differ only in line endings. Keep the textual dataset pins portable.
    return path.read_bytes().replace(b'\r\n', b'\n')


def encode(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':'), allow_nan=False)


def load_inputs():
    paths = ('calendar/calendar_days.csv', 'config/workflow_definitions.csv', 'config/kpi_dictionary.csv',
             'config/reference_views.sql', 'config/escalation_rules.csv', 'org/managers.csv')
    files = {path: input_bytes(DATASET / path) for path in paths}
    config_hash = sha256()
    for path, content in files.items():
        config_hash.update(f'{path}\0{sha256(content).hexdigest()}\n'.encode())
    return files, config_hash.hexdigest()


def load_drops():
    records = defaultdict(list)
    gaps = defaultdict(list)
    digests = {}
    fingerprint = sha256()
    for drop in range(PINS[-1][1] + 1):
        folder = DATASET / 'drops' / f'day_{drop:03}'
        manifest_bytes = input_bytes(folder / 'manifest.json')
        manifest = json.loads(manifest_bytes)
        fingerprint.update(manifest_bytes)
        if manifest['drop_day'] != drop:
            raise ValueError(f'Unexpected manifest for drop {drop}')
        for source, columns in SOURCES.items():
            filename = f'{source}.csv'
            if filename not in manifest['files']:
                if drop:
                    gaps[source].append((drop, manifest['date']))
                continue
            content = input_bytes(folder / filename)
            fingerprint.update(f'{filename}\0{sha256(content).hexdigest()}\n'.encode())
            rows = read_csv(content)
            if len(rows) != manifest['files'][filename]:
                raise ValueError(f'Unexpected row count for {filename} in drop {drop}')
            for row in rows:
                normalized = {ALIASES.get(key, key): value or None for key, value in row.items()}
                identity = tuple(normalized[key] for key in columns[:3 if columns[1] == 'at' else 1])
                selected = {key: normalized[key] for key in columns if key != 'drop_day'}
                if source == 'crm_lead_events':
                    selected['drop_day'] = drop
                records[source].append((drop, identity, selected, normalized))
        digests[drop] = fingerprint.hexdigest()
    return records, gaps, digests


def canonical_rows(records, columns, observation, last_drop):
    # Match existing extraction conventions for aliases, canonical keys and conflicting copies.
    rows = {}
    conflicts = set()
    effective_dates = defaultdict(set)
    for drop, key, row, normalized in records:
        if drop > last_drop:
            break
        effective = row[columns[1]][:10]
        if effective > observation:
            continue
        effective_dates[drop].add(effective)
        if key in rows and rows[key][1] != normalized:
            conflicts.add(key)
        rows.setdefault(key, (row, normalized))
    if conflicts:
        raise ValueError(f'Conflicting canonical records in {columns[0]} through drop {last_drop}')
    return [row for row, _ in rows.values()], effective_dates


def missing_dates(source, gaps, effective_dates, observation, last_drop):
    missing = set()
    for gap_drop, day in gaps[source]:
        if gap_drop > last_drop or day > observation:
            continue
        # The training dataset documents only this replay repair. Do not infer completeness from any late row.
        repaired = (source in ('tickets', 'ticket_events') and gap_drop == 66 and last_drop >= 67
                    and day in effective_dates[67])
        if not repaired:
            missing.add(day)
    return missing


class SqlMedian:
    def __init__(self):
        self.values = []

    def step(self, value):
        if value is not None:
            self.values.append(value)

    def finalize(self):
        return median(self.values) if self.values else None


def load_reference(db, records, gaps, files, calendar, observation, last_drop):
    db.create_aggregate('median', 1, SqlMedian)
    db.execute('CREATE TABLE cal (d TEXT)')
    db.executemany('INSERT INTO cal VALUES (?)', ((day,) for day in calendar.values() if day <= observation))
    missing = {}
    for source, columns in SOURCES.items():
        rows, effective_dates = canonical_rows(records[source], columns, observation, last_drop)
        missing[source] = missing_dates(source, gaps, effective_dates, observation, last_drop)
        db.execute(f'CREATE TABLE {source} ({", ".join(columns)})')
        db.executemany(f'INSERT INTO {source} VALUES ({", ".join("?" for _ in columns)})',
                       (tuple(row[key] for key in columns) for row in rows))
    db.executescript(files['config/reference_views.sql'].decode('utf-8-sig'))
    return missing


def measure(value=None, availability=AVAILABLE, freshness=None):
    return {'availability': availability, 'freshness': freshness or ('current' if value is not None else 'unknown'),
            'value': value}


def ratio(numerator, eligible):
    if eligible is None:
        return measure(availability=MISSING)
    if eligible == 0:
        return measure(availability=EMPTY, freshness='current')
    return measure(100 * numerator / eligible)


def threshold_severity(value, warn, crit, direction):
    if value is None:
        return 'unknown'
    if value * direction <= crit * direction:
        return 'critical'
    if value * direction <= warn * direction:
        return 'warning'
    return 'normal'


def kpi_result(definitions, kpi_id, value, unit):
    definition = definitions[kpi_id]
    target, warn, crit = (float(definition[key]) for key in ('target', 'warn', 'crit'))
    direction = int(definition['direction'])
    if definition['rule'] != 'threshold':
        raise ValueError(f'Unexpected rule for {kpi_id}')
    return {'id': kpi_id, 'unit': unit, 'value': value, 'target': target, 'warning': warn, 'critical': crit,
            'direction': 'higher-is-better' if direction == 1 else 'lower-is-better',
            'severity': threshold_severity(value['value'], warn, crit, direction)}


def stage_severity(assessment, related_metrics):
    severities = {metric['severity'] for metric in related_metrics}
    if 'critical' in severities:
        return 'critical'
    if assessment['kind'] == 'detected' or 'warning' in severities:
        return 'warning'
    if assessment['kind'] == 'clear' and 'unknown' not in severities:
        return 'normal'
    return 'unknown'


def assess_bottleneck(slow, late, assessed):
    if slow and late:
        return {'kind': 'detected', 'reason': 'both'}
    if slow or late:
        return {'kind': 'detected', 'reason': 'slowdown' if slow else 'overdue-backlog'}
    if assessed:
        return {'kind': 'clear'}
    return {'kind': 'unassessed', 'reason': 'insufficient-data'}


def owners(files, observation_day):
    scopes = {}
    for row in read_csv(files['org/managers.csv']):
        if int(row['effective_from_day']) <= observation_day:
            scopes[row['scope_entity']] = {'kind': 'assigned', 'scopeId': row['scope_entity'],
                                          'managerId': row['manager_id']}
    return scopes


def deadline_for(rule):
    hours = rule['sla_hours']
    if hours == 'promised_by':
        return {'kind': 'order-promise'}
    if hours:
        return {'kind': 'fixed-hours', 'hours': int(hours)}
    return {'kind': 'none'}


def timestamp(value):
    return datetime.fromisoformat(value) if value else None


def stage_due(deadline, start, promised_by):
    if deadline['kind'] == 'fixed-hours':
        return start + timedelta(hours=deadline['hours'])
    return timestamp(promised_by) if deadline['kind'] == 'order-promise' else None


def stage_interval(case, workflow, rule):
    start = timestamp(case[EVENT_COLUMNS[rule['from_event']]])
    end = timestamp(case[EVENT_COLUMNS[rule['to_event']]])
    terminal = timestamp(case[TERMINAL_COLUMNS[workflow]])
    if start is None or (end and end < start) or (terminal and terminal < (end or start)):
        return None
    return start, end, terminal


def case_facts(db):
    return {
        'WF1': list(db.execute('SELECT * FROM order_fact')),
        'WF2': list(db.execute("""
            SELECT t.*, r.last_reopened_at
            FROM ticket_fact t LEFT JOIN (
                SELECT ticket_id, MAX(at) AS last_reopened_at FROM ticket_events
                WHERE event='reopened' GROUP BY ticket_id
            ) r USING(ticket_id)
            WHERE team_id='T_CMP'""")),
        'WF3': list(db.execute('SELECT *, COALESCE(won_at,lost_at) closed_at FROM lead_fact')),
    }


def follow_up_durations(db, observation):
    return [hours(timestamp(row[0]) - timestamp(row[1])) for row in db.execute("""
        SELECT t.created_at, o.delivered_at FROM tickets t JOIN order_fact o USING(order_id)
        WHERE t.team_id='T_RSP' AND t.category='پیگیری سفارش'
          AND t.created_at >= o.delivered_at AND date(t.created_at)=?""", (observation,))]


def hours(duration):
    return duration.total_seconds() / 3600


@dataclass
class StageCounts:
    durations_hours: list[float] = field(default_factory=list)
    eligible: int = 0
    within_sla: int = 0
    opened: int = 0
    overdue: int = 0
    abandoned: int = 0
    incomplete_completions: bool = False
    incomplete_open: bool = False
    missing_open_promises: bool = False
    missing_completed_promises: bool = False


def case_stage_counts(cases, workflow, rule, stage_id, deadline, last_moment):
    result = StageCounts()
    for case in cases:
        if stage_id in ('WF2.2', 'WF2.3') and case['reopened'] == 1:
            # Without episode rules, keep ambiguous WIP and same-day completions outside known counts.
            from_column, to_column = (('first_response_at', 'inspected_at') if stage_id == 'WF2.2'
                                      else ('inspected_at', 'resolved_at'))
            if case[from_column]:
                end = timestamp(case[to_column])
                result.incomplete_completions |= bool(end and end.date() == last_moment.date())
                result.incomplete_open |= not case['resolved_at'] or case['last_reopened_at'] >= case['resolved_at']
            continue
        interval = stage_interval(case, workflow, rule)
        if interval is None:
            continue
        start, end, terminal = interval
        if stage_id == 'WF2.2' and not end:
            # A resolved case bypassed inspection. A still-open case has no recorded route decision.
            result.incomplete_open |= terminal is None
            continue
        due = stage_due(deadline, start, case['promised_by'] if workflow == 'WF1' else None)
        if end:
            if end.date() == last_moment.date():
                result.durations_hours.append(hours(end - start))
                result.eligible += due is not None
                result.within_sla += due is not None and end <= due
                result.missing_completed_promises |= deadline['kind'] == 'order-promise' and due is None
        elif terminal is None:
            if (stage_id == 'WF3.2' and not case['proposal_at']
                    and start + timedelta(days=14) <= last_moment):
                result.abandoned += 1
                continue
            result.opened += 1
            result.overdue += due is not None and due < last_moment
            result.missing_open_promises |= deadline['kind'] == 'order-promise' and due is None
    return result


def match_stage_kpis(db, definitions, stage_id, observation, duration, compliance, completion_status):
    if completion_status != AVAILABLE:
        return []
    results = []
    for kpi_id, kind in MATCHING_KPIS.get(stage_id, {}).items():
        observed = duration if kind == 'median' else compliance
        point = dict(db.execute(definitions[kpi_id]['sql'])).get(observation)
        # Reference SQL rounds to two digits for duration and one digit for SLA.
        tolerance = 0.00500001 if kind == 'median' else 0.05000001
        if observed['value'] is not None and point is not None and abs(observed['value'] - point) <= tolerance:
            results.append(kpi_result(definitions, kpi_id, measure(point), 'hours' if kind == 'median' else 'percent'))
        elif observed['availability'] in (EMPTY, MISSING) and point is None:
            results.append(kpi_result(definitions, kpi_id, observed, 'hours' if kind == 'median' else 'percent'))
    return results


def observed_count(value, status):
    if status == MISSING or (status == PARTIAL and value == 0):
        return measure(availability=status)
    return measure(value, status)


def build_stage(db, rule, observation, cases, gaps, scopes, definitions):
    workflow = rule['workflow_id']
    stage_id = f"{workflow}.{rule['stage_order']}"
    optional = stage_id == 'WF1.5'
    qualification = stage_id == 'WF3.2'
    to_end = datetime.combine(date.fromisoformat(observation), time.max)
    deadline = deadline_for(rule)
    target = float(rule['stage_target_median_h']) if rule['stage_target_median_h'] else None
    case_sources = (*CASE_SOURCES[workflow], 'tickets') if optional else CASE_SOURCES[workflow]
    gaps = set().union(*(gaps[source] for source in case_sources))
    completion_missing = observation in gaps
    if optional:
        counts = StageCounts(durations_hours=follow_up_durations(db, observation))
    else:
        counts = case_stage_counts(cases, workflow, rule, stage_id, deadline, to_end)
    durations = counts.durations_hours
    # Older source gaps can affect both active cases and completion intervals that cross the gap.
    completion_status = MISSING if completion_missing else PARTIAL if gaps or counts.incomplete_completions else AVAILABLE
    open_status = MISSING if gaps else PARTIAL if counts.incomplete_open else AVAILABLE
    completed = observed_count(len(durations), completion_status)
    duration = measure(median(durations), completion_status) if durations and completion_status != MISSING else measure(
        availability=EMPTY if completion_status == AVAILABLE else completion_status)
    if optional:
        compliance = numerator = population = open_count = late = measure(availability=NA)
        assessment = {'kind': 'unassessed', 'reason': 'no-registered-assessment'}
    else:
        sla_status = PARTIAL if completion_status == AVAILABLE and counts.missing_completed_promises else completion_status
        compliance = (ratio(counts.within_sla, counts.eligible) if sla_status == AVAILABLE
                      else measure(availability=sla_status))
        numerator = observed_count(counts.within_sla, sla_status)
        population = observed_count(counts.eligible, sla_status)
        open_count = observed_count(counts.opened, open_status)
        late_status = PARTIAL if open_status == AVAILABLE and counts.missing_open_promises else open_status
        late = observed_count(counts.overdue, late_status)
        assessment = assess_bottleneck(
            duration['availability'] == AVAILABLE and target is not None and duration['value'] > target,
            (late['value'] or 0) > 0,
            duration['availability'] == AVAILABLE and late['availability'] == AVAILABLE,
        )
    abandoned_count = measure(availability=NA)
    if qualification:
        abandoned_count = observed_count(counts.abandoned, open_status)
    owner = scopes[STAGE_SCOPES[stage_id]] if stage_id != 'WF3.1' else {
        'kind': 'unresolved', 'reason': 'first-contact-ownership', 'candidateScopeIds': ['T_DIG', 'T_ENT']}
    related = match_stage_kpis(db, definitions, stage_id, observation, duration, compliance, completion_status)
    statuses = {completed['availability'], open_count['availability'], compliance['availability'], late['availability']}
    availability = MISSING if completed['availability'] == MISSING and open_count['availability'] in (MISSING, NA) else (
        PARTIAL if statuses.intersection({MISSING, PARTIAL}) else AVAILABLE)
    return {
        'id': stage_id, 'label': rule['stage'], 'fromEvent': rule['from_event'], 'toEvent': rule['to_event'],
        'completionDate': observation, 'backlogAsOfDate': observation,
        'participation': 'optional' if optional else 'bypassable' if stage_id in ('WF2.2', 'WF2.3') else 'required',
        'applicability': 'applicable', 'ownership': owner, 'availability': availability,
        'freshness': 'unknown' if availability == MISSING else 'current',
        'severity': stage_severity(assessment, related), 'bottleneck': assessment, 'deadline': deadline,
        'medianTargetHours': target, 'medianHours': duration, 'completed': completed, 'open': open_count,
        'overdue': late, 'abandoned': abandoned_count,
        'sla': {'percentage': compliance, 'withinSla': numerator, 'eligible': population},
        'relatedMetrics': related, 'signals': measure(availability=MISSING),
    }


def workflow_sla(db, workflow, start, end, missing, definitions):
    kpi_id = WORKFLOW_KPIS[workflow]
    if any(day <= end for source in CASE_SOURCES[workflow] for day in missing[source]):
        # A historical source gap can hide a case or an event within the current calculation window.
        unavailable = measure(availability=MISSING)
        return kpi_result(definitions, kpi_id, unavailable, 'percent'), {
            'percentage': unavailable, 'eligible': unavailable, 'withinSla': unavailable}
    cohort = SLA_COHORTS[workflow]
    within, eligible, checked = db.execute(f'SELECT COALESCE(SUM(ok),0), COUNT(ok), ROUND(100.0*AVG(ok),1) '
                                            f'FROM ({cohort})', {'start': start, 'end': end}).fetchone()
    official = dict(db.execute(definitions[kpi_id]['sql'])).get(end)
    if checked != official:
        raise ValueError(f'Reference mismatch for {kpi_id} on {end}')
    percentage = measure(official) if official is not None else measure(availability=EMPTY, freshness='current')
    return kpi_result(definitions, kpi_id, percentage, 'percent'), {
        'percentage': percentage, 'eligible': measure(eligible), 'withinSla': measure(within)}


def bottleneck_count(stages):
    assessments = [stage['bottleneck']['kind'] for stage in stages
                   if stage['participation'] != 'optional' and stage['applicability'] != NA]
    detected = assessments.count('detected')
    if 'unassessed' not in assessments:
        return measure(detected)
    return measure(detected, PARTIAL) if detected else measure(availability=MISSING)


def build_snapshot(db, rules, definitions, files, observation_day, input_digest, config_digest, cutoff,
                   observation, gaps):
    scopes = owners(files, observation_day)
    cases = case_facts(db)
    workflows = []
    for workflow, kpi_id in WORKFLOW_KPIS.items():
        own_rules = [rule for rule in rules if rule['workflow_id'] == workflow]
        stages = [build_stage(db, rule, observation, cases[workflow], gaps, scopes, definitions) for rule in own_rules]
        window = 'rolling-seven-days' if kpi_id.endswith('_7D') else 'day'
        start = (date.fromisoformat(observation) - timedelta(days=6)).isoformat() if window != 'day' else observation
        kpi, sla = workflow_sla(db, workflow, start, observation, gaps, definitions)
        status = kpi['value']['availability']
        if status != MISSING and any(stage['availability'] in (MISSING, PARTIAL) for stage in stages):
            status = PARTIAL
        workflows.append({'id': workflow, 'label': own_rules[0]['name_fa'], 'scopeIds': own_rules[0]['units'].split('→'),
                          'ownership': scopes['ORG'], 'window': {'kind': window, 'startDate': start, 'endDate': observation},
                          'availability': status, 'freshness': 'unknown' if status == MISSING else 'current',
                          'severity': kpi['severity'], 'kpi': kpi, 'sla': sla, 'stages': stages,
                          'bottleneckCount': bottleneck_count(stages), 'signals': measure(availability=MISSING)})

    revision = (date.fromisoformat(cutoff) + timedelta(days=1)).isoformat()
    pin = f'{observation}:{cutoff}:{input_digest}:{config_digest}:{STAGE_POLICY}:{encode(workflows)}'
    identity = sha256(pin.encode()).hexdigest()
    return {'snapshot': {'id': f'arka-workflow-{identity}', 'observationDate': observation, 'dataCutoff': cutoff,
                         'revisionMorning': revision},
            'provenance': {'kind': 'dataset', 'source': 'docs/arka_dataset', 'inputsSha256': input_digest,
                           'configurationSha256': config_digest, 'stageSeverityPolicy': STAGE_POLICY},
            'organizationScopeId': 'ORG', 'workflows': workflows}


def build_scenarios(base, definitions):
    scenario = deepcopy(base)
    identity = scenario['snapshot']
    scenario['provenance'] = {'kind': 'synthetic', 'scenario': 'display-states', 'baseSnapshotId': identity['id'],
                              'stageSeverityPolicy': STAGE_POLICY}
    identity['id'] = 'synthetic-display-states'
    wf1, wf2, wf3 = scenario['workflows']
    # Issue #46's illustrative pair. The fixture marks the complete snapshot as synthetic.
    picking = wf1['stages'][1]
    picking.update(medianHours=measure(9), completed=measure(100),
                   sla={'percentage': measure(78), 'withinSla': measure(78), 'eligible': measure(100)})
    picking['bottleneck'] = assess_bottleneck(True, (picking['overdue']['value'] or 0) > 0, True)
    picking['relatedMetrics'] = [kpi_result(definitions, 'K_WH_PICK_MED', measure(9), 'hours'),
                                 kpi_result(definitions, 'K_WH_PICK_12H_PCT', measure(78), 'percent')]
    picking['severity'] = stage_severity(picking['bottleneck'], picking['relatedMetrics'])
    wf1['bottleneckCount'] = bottleneck_count(wf1['stages'])
    # A display-only signal reference demonstrates lifecycle independent of stage severity.
    picking['signals'] = measure([{'id': 'synthetic-picking-signal', 'lifecycle': 'ongoing'}])
    bypass = wf2['stages'][1]
    bypass.update(applicability=NA, availability=NA, freshness='unknown', severity='unknown',
                  bottleneck={'kind': 'unassessed', 'reason': 'no-registered-assessment'},
                  medianHours=measure(availability=NA), completed=measure(availability=NA),
                  open=measure(availability=NA), overdue=measure(availability=NA),
                  sla={key: measure(availability=NA) for key in bypass['sla']})
    wf2['bottleneckCount'] = bottleneck_count(wf2['stages'])
    first_contact = wf3['stages'][0]
    first_contact.update(freshness='stale', completed=measure(0, freshness='stale'),
                         medianHours=measure(availability=EMPTY, freshness='stale'),
                         sla={'percentage': measure(availability=EMPTY, freshness='stale'),
                              'withinSla': measure(0, freshness='stale'), 'eligible': measure(0, freshness='stale')},
                         severity='warning', bottleneck={'kind': 'detected', 'reason': 'overdue-backlog'},
                         open=measure(2, freshness='stale'), overdue=measure(1, freshness='stale'))
    wf3['bottleneckCount'] = bottleneck_count(wf3['stages'])
    return {'display-states': scenario}


def build_fixture():
    files, config_digest = load_inputs()
    calendar = {int(row['day_idx']): row['date'] for row in read_csv(files['calendar/calendar_days.csv'])}
    definitions = {row['kpi_id']: row for row in read_csv(files['config/kpi_dictionary.csv'])}
    rules = read_csv(files['config/workflow_definitions.csv'])
    records, gaps, digests = load_drops()
    snapshots = []
    for observation_day, last_drop in PINS:
        observation, cutoff = calendar[observation_day], calendar[last_drop]
        with closing(sqlite3.connect(':memory:')) as db:
            db.row_factory = sqlite3.Row
            missing = load_reference(db, records, gaps, files, calendar, observation, last_drop)
            snapshots.append(build_snapshot(db, rules, definitions, files, observation_day, digests[last_drop],
                                            config_digest, cutoff, observation, missing))
    return snapshots, build_scenarios(snapshots[2], definitions)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true', help='Verify the fixture matches a fresh extraction.')
    args = parser.parse_args()
    snapshots, scenarios = build_fixture()
    rows = ',\n'.join(f'    {encode(snapshot)}' for snapshot in snapshots)
    content = f'{{\n  "snapshots": [\n{rows}\n  ],\n  "scenarios": {encode(scenarios)}\n}}\n'
    if args.check:
        if input_bytes(FIXTURE) != content.encode('utf-8'):
            parser.exit(1, f'{FIXTURE.name} differs from regenerated data.\n')
    else:
        FIXTURE.parent.mkdir(parents=True, exist_ok=True)
        FIXTURE.write_text(content, encoding='utf-8', newline='\n')
    print(f'{len(snapshots)} dataset snapshots, {len(scenarios)} synthetic scenario')


if __name__ == '__main__':
    main()
