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
RECORD_FIXTURE = FIXTURE.with_name('workflow-supporting-records.json')
# Each pair is (observation day, last input drop). Both revisions of day 66 are intentional.
PINS = ((61, 61), (65, 65), (66, 66), (66, 67), (67, 67), (70, 70), (76, 76), (82, 82), (90, 90))
RECORD_PINS = {
    (70, 70): ('WF1.1', 'WF1.2'),
    (90, 90): ('WF2.3', 'WF3.2'),
}
SOURCES = {
    'orders': ('order_id', 'created_at', 'promised_by', 'channel', 'city', 'order_value_toman'),
    'order_events': ('order_id', 'at', 'event', 'amount_toman'),
    'tickets': ('ticket_id', 'created_at', 'team_id', 'category', 'order_id'),
    'ticket_events': ('ticket_id', 'at', 'event'),
    'crm_leads': ('lead_id', 'created_at'),
    'crm_lead_events': ('lead_id', 'at', 'event', 'contract_value_toman', 'drop_day'),
    'web_sessions': ('channel', 'date', 'sessions'),
    'mkt_daily': ('source', 'date', 'spend_toman', 'leads'),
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
STAGE_KPIS = {
    'WF1.1': (('K_SAL_PAYFAIL', 'K_SAL_PAYFAIL_BY_CH'), ('K_ORG_ORDERS', 'K_SAL_CONV')),
    'WF1.2': (('K_WH_PICK_MED', 'K_WH_PICK_12H_PCT', 'K_WH_BACKLOG'), ('K_OPS_PICK_MED',)),
    'WF1.3': (('K_SHP_HANDOVER_MED',), ('K_SHP_ONTIME',)),
    'WF1.4': (('K_SHP_ONTIME', 'K_SHP_ONTIME_BY_CITY'), ('K_SHP_DELIV_DAYS_MED',)),
    'WF1.5': ((), ('K_RSP_TICKETS_BY_CAT', 'K_RSP_FRT_MED')),
    'WF2.1': ((), ('K_CMP_TICKETS', 'K_CMP_BACKLOG', 'K_RSP_FRT_MED')),
    'WF2.2': (('K_WH_INSPECT_MED',), ()),
    'WF2.3': ((), ('K_CMP_RES_MED', 'K_CMP_RES_48H_PCT', 'K_CMP_BACKLOG')),
    'WF3.1': (('K_ENT_FC_SLA',), ('K_DIG_LEADS', 'K_DIG_CPL_7D')),
    'WF3.2': ((), ('K_ENT_FC_SLA',)),
    'WF3.3': ((), ()),
    'WF3.4': (('K_ENT_PIPELINE', 'K_ENT_WINRATE_30D'), ('K_ENT_CONTRACT_MTD',)),
}
STAGE_POLICY = 'wc-06.2-r6.2-r3-reference-v2'
PRIMARY_METRICS = json.loads((FIXTURE.parent.parent / 'workflow-primary-metrics.json').read_text(encoding='utf-8'))
RECORD_GRAINS = {'WF1': 'order', 'WF2': 'ticket', 'WF3': 'lead'}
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
                key_size = {'at': 3, 'date': 2}.get(columns[1], 1)
                identity = tuple(normalized[key] for key in columns[:key_size])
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
    db.execute('CREATE TABLE cal (d TEXT, jmonth TEXT)')
    db.executemany('INSERT INTO cal VALUES (?, ?)', (
        (row['date'], row['jmonth']) for row in calendar.values() if row['date'] <= observation))
    missing = {}
    for source, columns in SOURCES.items():
        rows, effective_dates = canonical_rows(records[source], columns, observation, last_drop)
        missing[source] = missing_dates(source, gaps, effective_dates, observation, last_drop)
        declarations = ', '.join(f'{key} NUMERIC' if key in (
            'contract_value_toman', 'order_value_toman', 'amount_toman', 'sessions', 'spend_toman', 'leads',
            'drop_day') else key for key in columns)
        db.execute(f'CREATE TABLE {source} ({declarations})')
        db.executemany(f'INSERT INTO {source} VALUES ({", ".join("?" for _ in columns)})',
                       (tuple(row[key] for key in columns) for row in rows))
    db.execute("""CREATE INDEX lead_value_corrections ON crm_lead_events(lead_id, drop_day DESC)
                  WHERE event='value_corrected'""")
    db.executescript(files['config/reference_views.sql'].decode('utf-8-sig'))
    return missing


def measure(value=None, availability=AVAILABLE, freshness=None):
    reading = {'availability': availability, 'value': value}
    if freshness:
        reading['freshness'] = freshness
    return reading


def ratio(numerator, eligible):
    if eligible is None:
        return measure(availability=MISSING)
    if eligible == 0:
        return measure(availability=EMPTY, freshness='current')
    return measure(100 * numerator / eligible)


def coverage(status=AVAILABLE, *reasons):
    return {'status': {AVAILABLE: 'complete', MISSING: 'unknown', NA: NA}.get(status, status),
            'reasonCodes': list(reasons)}


def counts_reading(value, status):
    if status in (MISSING, NA) or status == PARTIAL and value == 0:
        return measure(availability=status)
    return measure(value, status)


def threshold_severity(value, warn, crit, direction):
    if value is None:
        return 'unknown'
    if direction * (value - crit) <= 0:
        return 'critical'
    return 'warning' if direction * (value - warn) <= 0 else 'normal'


def target_deviation(value, target):
    return {'difference': round(value - target, 10),
            'relation': 'above' if value > target else 'below' if value < target else 'at'}


def owners(files, observation_day):
    return {row['scope_entity']: {'kind': 'assigned', 'scopeId': row['scope_entity'], 'role': row['role_fa']}
            for row in read_csv(files['org/managers.csv']) if int(row['effective_from_day']) <= observation_day}


def deadline_for(rule):
    hours = rule['sla_hours']
    if hours == 'promised_by':
        return {'kind': 'order-promise'}
    if hours:
        return {'kind': 'fixed-hours', 'hours': int(hours)}
    return {'kind': 'none'}


def timestamp(value):
    return datetime.fromisoformat(value) if value else None


def day_window(day, basis, kind='day', start=None):
    return {'kind': kind, 'startDate': start or day, 'endDate': day, 'basis': basis}


def stock_period(cutoff, basis, inclusive=False):
    return {'kind': 'as-of', 'at': cutoff.isoformat(timespec='seconds') + '+03:30', 'basis': basis,
            'boundary': 'inclusive' if inclusive else 'exclusive'}


def case_facts(db):
    orders = db.execute('SELECT * FROM order_fact')
    leads = db.execute('SELECT *, COALESCE(won_at,lost_at) closed_at FROM lead_fact')
    # Preserve the first known resolution. Later events do not define a new SLA episode.
    complaints = db.execute("""
        WITH first_events AS (
            SELECT t.*, MIN(CASE WHEN e.event='first_response' AND e.at >= t.created_at THEN e.at END)
                       AS first_response_at,
                   MIN(CASE WHEN e.event='resolved' AND e.at >= t.created_at THEN e.at END) AS resolved_at,
                   MAX(CASE WHEN e.event='reopened' THEN e.at END) AS last_reopened_at
            FROM tickets t LEFT JOIN ticket_events e USING(ticket_id) WHERE t.team_id='T_CMP'
            GROUP BY t.ticket_id
        )
        SELECT f.*, MIN(CASE WHEN e.event='inspected' AND e.at >= f.first_response_at
                         AND (f.resolved_at IS NULL OR e.at <= f.resolved_at) THEN e.at END) AS inspected_at,
               COUNT(DISTINCT CASE WHEN e.event='inspected' THEN e.at END) AS inspection_events,
               MAX(CASE WHEN e.event='inspected' THEN e.at END) AS last_observed_inspection_at,
               MAX(CASE WHEN e.event='resolved' THEN e.at END) AS last_resolved_at
        FROM first_events f LEFT JOIN ticket_events e USING(ticket_id) GROUP BY f.ticket_id
    """)
    return {workflow: [dict(row) for row in rows] for workflow, rows in
            (('WF1', orders), ('WF2', complaints), ('WF3', leads))}


def hours(duration):
    return duration.total_seconds() / 3600


def increment(groups, group):
    groups[group] = groups.get(group, 0) + 1


@dataclass
class StageCounts:
    durations: list[float] = field(default_factory=list)
    ages: list[float] = field(default_factory=list)
    daily: dict[str, int] = field(default_factory=dict)
    opening: dict[str, int] = field(default_factory=dict)
    closing: dict[str, int] = field(default_factory=dict)
    by_city: dict[str, dict[str, int]] = field(default_factory=dict)


def stock_group(stage_id, case, start, end, terminal, at):
    if start >= at or (end and end < at) or (terminal and terminal < at):
        return None
    if stage_id == 'WF1.1':
        failed = timestamp(case.get('failed_at'))
        return 'failed-unpaid' if failed and failed < at else 'unknown-unpaid'
    if stage_id == 'WF2.2':
        return 'unknown-route'
    if stage_id == 'WF3.2':
        proposal = timestamp(case.get('proposal_at'))
        if start + timedelta(days=14) < at:
            if proposal and proposal < at:
                return 'unknown-progression'
            return 'abandoned'
    return 'open'


def business_instant(at):
    return at.isoformat() + '+03:30'


def record_events(*points):
    dated = ((code, at) for code, at in points if at is not None)
    return [{'code': code, 'at': business_instant(at)}
            for code, at in sorted(dated, key=lambda point: point[1])]


def case_stage_counts(cases, workflow, rule, stage_id, deadline, day_end, record_rows=None):
    result = StageCounts()
    day_start = day_end - timedelta(days=1)
    for case in cases:
        if stage_id == 'WF3.4' and case.get('won_at') and case.get('lost_at'):
            latest = timestamp(max(case['won_at'], case['lost_at']))
            if day_start <= latest < day_end:
                increment(result.daily, 'conflicting-outcome')
            continue
        start = timestamp(case.get(EVENT_COLUMNS[rule['from_event']]))
        end = timestamp(case.get(EVENT_COLUMNS[rule['to_event']]))
        terminal = timestamp(case.get(TERMINAL_COLUMNS[workflow]))
        reopened = timestamp(case.get('last_reopened_at'))
        observed_inspection = timestamp(case.get('last_observed_inspection_at'))
        if stage_id == 'WF2.3' and reopened and terminal and terminal <= reopened < day_end:
            latest_resolution = timestamp(case.get('last_resolved_at'))
            if not latest_resolution or latest_resolution <= reopened:
                increment(result.closing, 'reopened-pending')
            if day_start <= reopened:
                increment(result.daily, 'reopened')
                if record_rows is not None:
                    record_rows.append((case['ticket_id'], {
                        'kind': 'ticket', 'events': record_events(('resolved', terminal), ('reopened', reopened)),
                        'outcomeCode': 'reopened',
                    }))
        if stage_id == 'WF2.1' and not end and (observed_inspection or terminal):
            downstream = observed_inspection or terminal
            if day_start <= downstream < day_end:
                increment(result.daily, 'incomplete-chain')
            continue
        if stage_id == 'WF2.3' and not start:
            if observed_inspection and day_start <= (terminal or observed_inspection) < day_end:
                increment(result.daily, 'incomplete-chain')
            continue
        if not start or (end and end < start) or (terminal and terminal < start):
            if (end and day_start <= end < day_end) or (observed_inspection and
                                                       day_start <= observed_inspection < day_end and not start):
                increment(result.daily, 'incomplete-chain')
            continue
        if workflow == 'WF1' and end and terminal and terminal < end:
            if day_start <= end < day_end:
                increment(result.daily, 'incomplete-chain')
            end = None
        due = (start + timedelta(hours=deadline['hours']) if deadline['kind'] == 'fixed-hours'
               else timestamp(case.get('promised_by')))
        close = stock_group(stage_id, case, start, end, terminal, day_end)
        opening = stock_group(stage_id, case, start, end, terminal, day_start)
        if opening:
            increment(result.opening, opening)
        if close:
            increment(result.closing, close)
        if record_rows is not None and close == 'abandoned':
            record_rows.append((case['lead_id'], {
                'kind': 'lead', 'events': record_events(('first_contact', start)),
                'outcomeCode': 'abandoned', 'dueAt': business_instant(start + timedelta(days=14)),
            }))
        if close == 'open':
            result.ages.append(hours(day_end - start))
            if due is None:
                increment(result.closing, 'missing-promise')
            elif due < day_end:
                increment(result.closing, 'overdue')
            if stage_id == 'WF1.4' and case.get('city'):
                city = result.by_city.setdefault(case['city'], {})
                increment(city, 'open')
                if due is not None and due < day_end:
                    increment(city, 'overdue')
        if day_start <= start < day_end:
            increment(result.daily, 'entered')
        abandoned_before_exit = stage_id == 'WF3.2' and terminal and start + timedelta(days=14) < terminal
        if terminal and day_start <= terminal < day_end and (end is None or terminal < end) and not abandoned_before_exit:
            increment(result.daily, 'other-exit')
        if stage_id == 'WF2.2' and terminal and day_start <= terminal < day_end and end is None:
            increment(result.daily, 'unknown-route' if case.get('inspection_events') else 'observed-bypass')
        if stage_id == 'WF3.2':
            abandoned_at = start + timedelta(days=14)
            progress = min((point for point in (end, terminal, timestamp(case.get('proposal_at'))) if point),
                           default=None)
            if day_start <= abandoned_at < day_end and (not progress or progress > abandoned_at):
                increment(result.daily, 'abandonment-exit')
            if progress and abandoned_at < progress < day_end:
                increment(result.closing, 'historical-abandonment')
                if day_start <= progress:
                    increment(result.daily, 'progress-after-abandonment')
        if not end or not day_start <= end < day_end:
            continue
        result.durations.append(hours(end - start))
        if due is None:
            increment(result.daily, 'missing-promise')
        else:
            increment(result.daily, 'eligible')
            increment(result.daily, 'within-sla' if end <= due else 'late')
            if record_rows is not None and stage_id == 'WF1.2' and end > due:
                record_rows.append((case['order_id'], {
                    'kind': 'order', 'events': record_events(('paid', start), ('picked', end)),
                    'outcomeCode': 'late', 'durationHours': round(hours(end - start), 6),
                }))
    return result


def follow_up(db, observation):
    counts = StageCounts()
    orders = set()
    for row in db.execute("""
        SELECT t.order_id, t.created_at, o.delivered_at FROM tickets t LEFT JOIN order_fact o USING(order_id)
        WHERE t.team_id='T_RSP' AND t.category='پیگیری سفارش' AND date(t.created_at)=?
    """, (observation,)):
        if not row['delivered_at']:
            increment(counts.daily, 'unverified-link')
        elif row['created_at'] < row['delivered_at']:
            increment(counts.daily, 'pre-delivery-contact')
        else:
            orders.add(row['order_id'])
            counts.durations.append(hours(timestamp(row['created_at']) - timestamp(row['delivered_at'])))
    return counts, len(orders)


GROUP_LABELS = {
    'completed': 'تکمیل معتبر', 'eligible': 'مشمول', 'within-sla': 'در مهلت', 'late': 'تکمیل دیرهنگام',
    'open': 'کار فعال', 'overdue': 'کار معوق', 'opening': 'موجودی آغاز', 'entered': 'ورود',
    'other-exit': 'سایر خروج‌ها', 'cancelled': 'لغو پیش از تکمیل', 'abandoned': 'رهاشده در برش',
    'abandonment-exit': 'خروج بر اثر رهاشدن', 'historical-abandonment': 'رهاشدن پیش از پیشرفت بعدی',
    'progress-after-abandonment': 'پیشرفت بعد از رهاشدن', 'unknown-progression': 'پیشرفت نامعلوم',
    'failed-unpaid': 'ناموفق و پرداخت‌نشده', 'unknown-unpaid': 'پرداخت‌نشده با وضعیت نامعلوم',
    'missing-promise': 'وعدهٔ تحویل ناموجود', 'incomplete-chain': 'زنجیرهٔ ناقص',
    'unknown-route': 'مسیر نامعلوم', 'observed-bypass': 'عبور مشاهده‌شده بدون بازرسی',
    'reopened': 'بازگشایی مشاهده‌شده', 'reopened-pending': 'بازگشایی در انتظار نتیجهٔ معلوم',
    'unverified-link': 'پیوند تأییدنشده', 'pre-delivery-contact': 'تماس پیش از تحویل',
    'unique-orders': 'سفارش یکتای دارای پیگیری', 'won': 'برد', 'lost': 'باخت',
    'conflicting-outcome': 'خروج متناقض',
}


class Aggregate:
    def __init__(self):
        self.definitions = {}
        self.populations = {}
        self.results = {}

    def population(self, identity, scope, period, grain, groups, evidence):
        self.populations[identity] = {'scopeId': scope, 'period': period, 'grain': grain,
                                      'groups': groups, 'coverage': evidence}
        return identity

    def result(self, identity, metric, definition, population, reading, evaluation, **details):
        if self.definitions.setdefault(metric, definition) != definition:
            raise ValueError(f'Conflicting definition for {metric}')
        self.results[identity] = {'metricId': metric, 'populationId': population, 'reading': reading,
                                  'evaluation': evaluation, **details}
        return identity

    def group_rows(self, population, groups):
        rows = []
        for group in groups:
            metric = f'stage.{group}'
            definition = {'kind': 'supplementary', 'label': GROUP_LABELS[group], 'unit': 'count',
                          'precision': 0, 'rule': {'kind': 'informational'}}
            result = self.result(f'{population}:{group}', metric, definition, population,
                                 {'kind': 'count', 'groupId': group}, {'severity': 'undefined'})
            rows.append({'resultId': result, 'relation': 'supplementary'})
        return rows


def scalar_row(aggregate, stage, key, label, unit, population, reading, target=None, contributing=None):
    metric = f'stage.{key}'
    if target is not None:
        metric = f'{metric}.{stage}'
    definition = {'kind': 'supplementary', 'label': label, 'unit': unit, 'precision': 2,
                  'rule': {'kind': 'informational'}}
    evaluation = {'severity': 'undefined'}
    value = reading['observation']['value']
    if target is not None:
        definition.update(direction='lower-is-better', rule={'kind': 'target-only', 'target': target})
        evaluation = {'severity': 'unknown'}
        if value is not None:
            evaluation['targetDeviation'] = target_deviation(value, target)
            if reading['observation']['availability'] == AVAILABLE:
                evaluation['severity'] = 'warning' if value > target else 'normal'
    details = {'contributingGroupId': contributing} if contributing else {}
    result = aggregate.result(f'{stage}:{key}', metric, definition, population, reading, evaluation, **details)
    return {'resultId': result, 'relation': 'supplementary'}


def scalar(observation, numerator=None, denominator=None):
    result = {'kind': 'scalar', 'observation': observation}
    if numerator and denominator:
        result.update(numeratorGroupId=numerator, denominatorGroupId=denominator)
    return result


def stage_cases(db, cases, aggregate, rule, stage, observation, gaps, scope, record_rows=None):
    workflow = rule['workflow_id']
    optional = stage == 'WF1.5'
    end = datetime.combine(date.fromisoformat(observation) + timedelta(days=1), time.min)
    deadline = deadline_for(rule)
    if optional:
        metrics, unique = follow_up(db, observation)
        metrics.daily['unique-orders'] = unique
    else:
        metrics = case_stage_counts(cases[workflow], workflow, rule, stage, deadline, end, record_rows)

    missing = observation in gaps
    incomplete = bool(gaps or metrics.daily.get('incomplete-chain'))
    status = MISSING if missing else PARTIAL if incomplete else AVAILABLE
    stock_status = MISSING if gaps else AVAILABLE
    day_groups = {'completed': counts_reading(len(metrics.durations), status)}
    day_keys = ['eligible', 'within-sla', 'late', 'incomplete-chain']
    flow_keys = {'entered': 'stage-entry'} if stage != 'WF2.2' and not optional else {}
    if optional:
        day_keys = ['pre-delivery-contact', 'unverified-link']
    elif workflow == 'WF1':
        flow_keys['cancelled'] = 'cancelled-before-completion'
        metrics.daily['cancelled'] = metrics.daily.get('other-exit', 0)
    if stage == 'WF1.4':
        day_keys.append('missing-promise')
    if stage == 'WF2.2':
        flow_keys.update({'observed-bypass': 'resolved-without-inspection', 'unknown-route': 'route-unverified-at-resolution'})
    if stage == 'WF2.3':
        flow_keys['reopened'] = 'reopened-after-observed-resolution'
    if stage in ('WF2.1', 'WF3.1', 'WF3.2', 'WF3.3'):
        flow_keys['other-exit'] = 'terminal-before-completion'
    if stage == 'WF3.2':
        flow_keys.update({'abandonment-exit': 'abandonment-deadline', 'progress-after-abandonment': 'observed-later-progression'})
    if stage == 'WF3.4':
        day_keys.extend(('won', 'lost', 'conflicting-outcome'))
        day_start = end - timedelta(days=1)
        for case in cases[workflow]:
            closed = timestamp(case['closed_at'])
            proposed = timestamp(case['proposal_at'])
            if closed and proposed and proposed <= closed and day_start <= closed < end:
                if not (case['won_at'] and case['lost_at']):
                    increment(metrics.daily, 'won' if case['won_at'] else 'lost')

    for group in day_keys:
        day_groups[group] = counts_reading(metrics.daily.get(group, 0), status)
    day_period = day_window(observation, 'ticket-created' if optional else rule['to_event'])
    completion = aggregate.population(f'{stage}:daily', scope, day_period, 'ticket' if optional else
                                      RECORD_GRAINS[workflow], day_groups,
                                      coverage(status, *(['source-or-chain-gap'] if status != AVAILABLE else [])))
    rows = aggregate.group_rows(completion, day_groups)
    for group, basis in flow_keys.items():
        group_status = MISSING if group == 'observed-bypass' and incomplete else status
        flow = aggregate.population(f'{stage}:{group}', scope, day_window(observation, basis),
                                    RECORD_GRAINS[workflow], {group: counts_reading(metrics.daily.get(group, 0), group_status)},
                                    coverage(group_status, *(['source-or-chain-gap'] if group_status != AVAILABLE else [])))
        rows.extend(aggregate.group_rows(flow, (group,)))
    median_status = status if status != AVAILABLE or metrics.durations else EMPTY
    timing = measure(round(median(metrics.durations), 6), status) if metrics.durations and not missing else measure(
        availability=median_status)
    target = float(rule['stage_target_median_h']) if rule['stage_target_median_h'] else None
    rows.append(scalar_row(aggregate, stage, 'elapsed-median', 'میانهٔ زمان', 'hours', completion,
                           scalar(timing), target, 'completed'))
    if optional:
        orders = aggregate.population(f'{stage}:linked-orders', scope, day_period, 'order',
                                      {'unique-orders': counts_reading(metrics.daily['unique-orders'], status)},
                                      aggregate.populations[completion]['coverage'])
        rows.extend(aggregate.group_rows(orders, ('unique-orders',)))
        return rows, status
    rate_status = PARTIAL if status == AVAILABLE and metrics.daily.get('missing-promise') else status
    numerator, denominator = (day_groups[key]['value'] for key in ('within-sla', 'eligible'))
    rate = ratio(numerator, denominator) if numerator is not None and denominator is not None else measure(
        availability=rate_status)
    if rate_status != AVAILABLE:
        rate = measure(rate['value'] if rate_status == PARTIAL else None, rate_status)
    rows.append(scalar_row(aggregate, stage, 'sla', 'رعایت تعهد زمانی مرحله', 'percent', completion,
                           scalar(rate, 'within-sla', 'eligible')))

    keys = ['open', 'overdue']
    if stage == 'WF1.1':
        keys.extend(('failed-unpaid', 'unknown-unpaid'))
    if stage == 'WF1.4':
        keys.append('missing-promise')
    if stage == 'WF2.2':
        keys.append('unknown-route')
    if stage == 'WF2.3':
        keys.append('reopened-pending')
    if stage == 'WF3.2':
        keys.extend(('abandoned', 'historical-abandonment', 'unknown-progression'))
    reasons = []
    stock_groups = {}
    for key in keys:
        flag = stock_status
        if key in ('open', 'overdue') and stage in ('WF1.1', 'WF2.2'):
            flag = MISSING
        elif key == 'overdue' and (metrics.closing.get('missing-promise') or
                                  metrics.closing.get('reopened-pending')):
            flag = PARTIAL if not gaps else MISSING
        elif key == 'open' and metrics.closing.get('reopened-pending') and not gaps:
            flag = PARTIAL
        stock_groups[key] = counts_reading(metrics.closing.get(key, 0), flag)
    if gaps:
        reasons.append('source-gap')
    if stage == 'WF1.1':
        reasons.append('payment-active-state-unverified')
    if stage == 'WF2.2':
        reasons.append('inspection-route-unverified')
    if metrics.closing.get('reopened-pending'):
        reasons.append('reopened-episode-unassigned')
    if metrics.closing.get('missing-promise'):
        reasons.append('missing-order-promise')
    if metrics.closing.get('unknown-progression'):
        reasons.append('lead-progression-unresolved')
    stock_coverage = MISSING if gaps else PARTIAL if reasons else AVAILABLE
    stock = aggregate.population(f'{stage}:closing', scope, stock_period(end, 'end-of-business-day'),
                                 RECORD_GRAINS[workflow], stock_groups, coverage(stock_coverage, *reasons))
    rows.extend(aggregate.group_rows(stock, keys))
    if stage in ('WF1.2', 'WF1.4', 'WF3.2', 'WF3.3'):
        opening = aggregate.population(f'{stage}:opening', scope,
                                       stock_period(end - timedelta(days=1), 'start-of-business-day'),
                                       RECORD_GRAINS[workflow],
                                       {'opening': counts_reading(metrics.opening.get('open', 0), stock_status)},
                                       coverage(stock_status, *(['source-gap'] if gaps else [])))
        rows.extend(aggregate.group_rows(opening, ('opening',)))
    if stage not in ('WF1.1', 'WF2.2'):
        age = counts_reading(round(median(metrics.ages), 6), stock_coverage) if metrics.ages else measure(
            availability=EMPTY if stock_coverage == AVAILABLE else stock_coverage)
        rows.append(scalar_row(aggregate, stage, 'open-age-median', 'میانهٔ سن کار باز', 'hours', stock,
                               scalar(age), contributing='open'))
    if stage == 'WF3.1':
        rows.append(contact_rate_row(aggregate, cases[workflow], stage, scope, end, gaps))
    if stage == 'WF1.4':
        for city, city_groups in sorted(metrics.by_city.items()):
            population = aggregate.population(f'{stage}:closing:{city}', scope,
                                              stock_period(end, 'end-of-business-day'), 'order',
                                              {key: counts_reading(city_groups.get(key, 0), stock_groups[key]['availability'])
                                               for key in ('open', 'overdue')}, coverage(stock_coverage, *reasons))
            new_rows = aggregate.group_rows(population, ('open', 'overdue'))
            for row in new_rows:
                aggregate.results[row['resultId']]['dimension'] = {'key': 'city', 'value': city}
            rows.extend(new_rows)
    return rows, MISSING if missing else PARTIAL if status != AVAILABLE or reasons else AVAILABLE


def contact_rate_row(aggregate, cases, stage, scope, end, gaps):
    start = end - timedelta(days=2)
    eligible = 0
    reached = 0
    for case in cases:
        created = timestamp(case['created_at'])
        contacted = timestamp(case['first_contact_at'])
        if start <= created < start + timedelta(days=1):
            eligible += 1
            reached += contacted is not None and created <= contacted <= created + timedelta(hours=24)
    status = MISSING if gaps else AVAILABLE
    start_date = start.date().isoformat()
    groups = {'eligible': counts_reading(eligible, status), 'within-sla': counts_reading(reached, status)}
    population = aggregate.population(f'{stage}:mature-entry-cohort', scope,
                                      day_window(start_date, 'lead-created-with-24-hours-of-observation'),
                                      'lead', groups, coverage(status, *(['source-gap'] if gaps else [])))
    reading = measure(availability=MISSING) if gaps else ratio(reached, eligible)
    return scalar_row(aggregate, stage, 'entry-cohort-contact', 'تماس در ۲۴ ساعت برای گروه ثبت', 'percent',
                      population, scalar(reading, 'within-sla', 'eligible'))

# Basis, record grain, and source family of each registered result.
OFFICIAL_BASIS = {
    'K_WF1_SLA': ('delivered', 'order', 'WF1'),
    'K_WF2_SLA': ('resolved', 'ticket', 'WF2'),
    'K_WF3_SLA_7D': ('closed', 'lead', 'WF3'),
    'K_SAL_PAYFAIL': ('order-created', 'order', 'WF1'),
    'K_SAL_PAYFAIL_BY_CH': ('order-created', 'order', 'WF1'),
    'K_ORG_ORDERS': ('order-created', 'order', 'WF1'),
    'K_SAL_CONV': ('order-and-session-day', 'aggregate-input', 'WF1'),
    'K_WH_PICK_MED': ('picked', 'order', 'WF1'),
    'K_WH_PICK_12H_PCT': ('picked', 'order', 'WF1'),
    'K_WH_BACKLOG': ('warehouse-backlog', 'order', 'WF1'),
    'K_OPS_PICK_MED': ('picked', 'order', 'WF1'),
    'K_SHP_HANDOVER_MED': ('handed-over', 'order', 'WF1'),
    'K_SHP_ONTIME': ('delivered', 'order', 'WF1'),
    'K_SHP_ONTIME_BY_CITY': ('delivered', 'order', 'WF1'),
    'K_SHP_DELIV_DAYS_MED': ('delivered', 'order', 'WF1'),
    'K_RSP_FRT_MED': ('first-response', 'ticket', 'WF2'),
    'K_RSP_TICKETS_BY_CAT': ('ticket-created', 'ticket', 'WF2'),
    'K_CMP_TICKETS': ('ticket-created', 'ticket', 'WF2'),
    'K_CMP_BACKLOG': ('complaint-backlog', 'ticket', 'WF2'),
    'K_WH_INSPECT_MED': ('inspected', 'ticket', 'WF2'),
    'K_CMP_RES_MED': ('resolved', 'ticket', 'WF2'),
    'K_CMP_RES_48H_PCT': ('resolved', 'ticket', 'WF2'),
    'K_ENT_FC_SLA': ('first-contact', 'lead', 'WF3'),
    'K_DIG_LEADS': ('paid-acquisition-day', 'aggregate-input', 'marketing'),
    'K_DIG_CPL_7D': ('paid-acquisition-day', 'aggregate-input', 'marketing'),
    'K_ENT_PIPELINE': ('proposal-backlog', 'opportunity', 'WF3'),
    'K_ENT_WINRATE_30D': ('closed', 'lead', 'WF3'),
    'K_ENT_CONTRACT_MTD': ('contract-win', 'lead', 'WF3'),
}
KPI_UNITS = {'%': 'percent', 'ساعت': 'hours', 'روز': 'days', 'عدد': 'count',
             'هزار تومان': 'thousand-toman', 'میلیون تومان': 'million-toman'}
TWO_DIGIT_KPIS = {'K_SAL_PAYFAIL', 'K_SAL_PAYFAIL_BY_CH', 'K_SAL_CONV', 'K_WH_PICK_MED', 'K_OPS_PICK_MED',
                  'K_SHP_HANDOVER_MED', 'K_SHP_DELIV_DAYS_MED', 'K_RSP_FRT_MED', 'K_WH_INSPECT_MED', 'K_CMP_RES_MED'}


def official_period(kpi, basis, day, calendar):
    if kpi in ('K_WH_BACKLOG', 'K_CMP_BACKLOG'):
        return stock_period(datetime.combine(date.fromisoformat(day), time(22)), basis, inclusive=True)
    if kpi == 'K_ENT_PIPELINE':
        return stock_period(datetime.combine(date.fromisoformat(day) + timedelta(days=1), time.min), basis)
    if kpi in ('K_WF3_SLA_7D', 'K_DIG_CPL_7D', 'K_ENT_WINRATE_30D'):
        width = 30 if kpi == 'K_ENT_WINRATE_30D' else 7
        return day_window(day, basis, 'rolling-thirty-days' if width == 30 else 'rolling-seven-days',
                          (date.fromisoformat(day) - timedelta(days=width - 1)).isoformat())
    if kpi == 'K_ENT_CONTRACT_MTD':
        month = calendar[day]['jmonth']
        return day_window(day, basis, 'month-to-date', min(key for key, row in calendar.items()
                                                          if row['jmonth'] == month))
    return day_window(day, basis)


# The cohort expressions match the registered SQL. Count NULL expressions outside the denominator.
RATIO_COHORTS = {
    'K_SAL_PAYFAIL': ('failed_at IS NOT NULL', 'order_fact', 'date(created_at)=:end'),
    'K_SAL_PAYFAIL_BY_CH': ('failed_at IS NOT NULL', 'order_fact', 'date(created_at)=:end AND channel=:dimension'),
    'K_WH_PICK_12H_PCT': ('(julianday(picked_at)-julianday(paid_at))*24<=12', 'order_fact',
                         'date(picked_at)=:end'),
    'K_SHP_ONTIME': ('delivered_at<=promised_by', 'order_fact', 'date(delivered_at)=:end'),
    'K_SHP_ONTIME_BY_CITY': ('delivered_at<=promised_by', 'order_fact', 'date(delivered_at)=:end AND city=:dimension'),
    'K_CMP_RES_48H_PCT': ('(julianday(resolved_at)-julianday(created_at))*24<=48', 'ticket_fact',
                          "team_id='T_CMP' AND date(resolved_at)=:end"),
    'K_ENT_FC_SLA': ('(julianday(first_contact_at)-julianday(created_at))*24<=24', 'lead_fact',
                     'date(first_contact_at)=:end'),
    'K_ENT_WINRATE_30D': ('won_at IS NOT NULL', 'lead_fact',
                         'date(COALESCE(won_at,lost_at)) BETWEEN :start AND :end'),
}
MEDIAN_COHORTS = {
    'K_WH_PICK_MED': ('order_fact', 'paid_at', 'picked_at', ''),
    'K_OPS_PICK_MED': ('order_fact', 'paid_at', 'picked_at', ''),
    'K_SHP_HANDOVER_MED': ('order_fact', 'picked_at', 'handed_over_at', ''),
    'K_SHP_DELIV_DAYS_MED': ('order_fact', 'paid_at', 'delivered_at', ''),
    'K_RSP_FRT_MED': ('ticket_fact', 'created_at', 'first_response_at', "AND team_id='T_RSP'"),
    'K_WH_INSPECT_MED': ('ticket_fact', 'first_response_at', 'inspected_at', ''),
    'K_CMP_RES_MED': ('ticket_fact', 'created_at', 'resolved_at', "AND team_id='T_CMP'"),
}


PAYMENT_OUTCOME_SQL = """CASE
    WHEN paid_at > failed_at THEN 'failed-then-paid'
    WHEN cancelled_at IS NOT NULL AND paid_at IS NULL THEN 'cancelled-unpaid'
    WHEN paid_at IS NULL THEN 'continuation-unverified'
    ELSE 'other-observed-payment' END"""


def official_groups(db, kpi, period, observation, dim, status):
    if kpi in WORKFLOW_KPIS.values() or kpi in RATIO_COHORTS:
        if kpi in RATIO_COHORTS:
            expression, table, predicate = RATIO_COHORTS[kpi]
            cohort = f'SELECT {expression} ok FROM {table} WHERE {predicate}'
        else:
            workflow = next(key for key, value in WORKFLOW_KPIS.items() if value == kpi)
            cohort = SLA_COHORTS[workflow]
        numerator, denominator, population = db.execute(
            f'SELECT COALESCE(SUM(ok),0), COUNT(ok), COUNT(*) FROM ({cohort})',
            {'start': period['startDate'], 'end': observation, 'dimension': dim}).fetchone()
        group = ('failed-attempt' if kpi.startswith('K_SAL_PAYFAIL') else
                 'won' if kpi == 'K_ENT_WINRATE_30D' else 'within-sla')
        groups = {key: counts_reading(value, status) for key, value in
                  ((group, numerator), ('eligible', denominator), ('late' if group == 'within-sla' else 'other',
                    denominator - numerator), ('excluded', population - denominator))}
        if group == 'failed-attempt':
            outcomes = dict(db.execute(f"""
                SELECT {PAYMENT_OUTCOME_SQL} outcome, COUNT(*)
                FROM {table} WHERE {predicate} AND ({expression})
                GROUP BY outcome
            """, {'end': observation, 'dimension': dim}))
            for outcome in ('failed-then-paid', 'cancelled-unpaid', 'continuation-unverified', 'other-observed-payment'):
                groups[outcome] = counts_reading(outcomes.get(outcome, 0), status)
        return groups, group, 'eligible'
    if kpi in MEDIAN_COHORTS:
        table, start, end, predicate = MEDIAN_COHORTS[kpi]
        population, contributing = db.execute(
            f'SELECT COUNT(*), COUNT({start}) FROM {table} WHERE date({end})=? {predicate}', (observation,)).fetchone()
        return {'contributing': counts_reading(contributing, status),
                'excluded': counts_reading(population - contributing, status)}, None, None
    return {}, None, None


def source_dates(kpi, family, missing):
    sources = CASE_SOURCES.get(family, ('mkt_daily',))
    if kpi == 'K_SAL_CONV':
        sources = ('orders', 'web_sessions')
    elif kpi in ('K_ORG_ORDERS',):
        sources = ('orders',)
    elif kpi in ('K_RSP_TICKETS_BY_CAT', 'K_CMP_TICKETS'):
        sources = ('tickets',)
    return set().union(*(missing[source] for source in sources))


def official_evaluation(rule, direction, value, points, dim, day, calendar, gaps):
    if rule['kind'] == 'informational':
        return {'severity': 'undefined'}
    if rule['kind'] == 'weekday-baseline':
        comparable = []
        for week in range(1, 5):
            prior = (date.fromisoformat(day) - timedelta(days=7 * week)).isoformat()
            if prior in calendar and calendar[prior]['is_holiday'] == '0' and prior not in gaps:
                point = points.get((prior, dim))
                if point is not None:
                    comparable.append(point)
        baseline = median(comparable) if comparable else None
        severity = 'unknown'
        if baseline and value is not None:
            deviation = 100 * direction * (baseline - value) / abs(baseline)
            severity = 'warning' if deviation > rule['adverseDeviationPercent'] else 'normal'
        return {'severity': severity, 'baseline': baseline}
    return {'severity': threshold_severity(value, rule['warning'], rule['critical'], direction),
            **({'targetDeviation': target_deviation(value, rule['target'])} if value is not None else {})}


def official_results(db, aggregate, definitions, observation, calendar, missing):
    result_ids = {}
    for kpi, (basis, grain, family) in OFFICIAL_BASIS.items():
        spec = definitions[kpi]
        dim_key = spec['dim']
        period = official_period(kpi, basis, observation, calendar)
        points = {(row[0], row[1] if dim_key else None): row[-1] for row in db.execute(spec['sql'])}
        dimensions = sorted({dim for _, dim in points if dim is not None}) if dim_key else [None]
        rule = {'kind': 'informational'}
        if spec['rule'] == 'threshold':
            rule = {'kind': 'threshold', 'target': float(spec['target']), 'warning': float(spec['warn']),
                    'critical': float(spec['crit'])}
        elif spec['rule'].startswith('dow_baseline:'):
            rule = {'kind': 'weekday-baseline', 'adverseDeviationPercent': float(spec['rule'].split(':')[1])}
        direction = int(spec['direction'])
        definition = {'kind': 'official', 'label': spec['name_fa'], 'unit': KPI_UNITS[spec['unit']],
                      'precision': 2 if kpi in TWO_DIGIT_KPIS else 0 if spec['unit'] in ('عدد', 'هزار تومان') else 1,
                      'direction': 'higher-is-better' if direction == 1 else 'lower-is-better', 'rule': rule}
        gaps = source_dates(kpi, family, missing)
        result_ids[kpi] = []
        for dim in dimensions:
            identity = kpi if dim is None else f'{kpi}:{dim}'
            figure = points.get((observation, dim))
            status = MISSING if gaps and (observation in gaps or figure is None) else PARTIAL if gaps else AVAILABLE
            if (kpi == 'K_CMP_BACKLOG' or kpi == 'K_WF2_SLA') and gaps:
                status = MISSING
            groups, numerator, denominator = official_groups(db, kpi, period, observation, dim, status)
            if figure is None or status == MISSING:
                value = measure(availability=EMPTY if status == AVAILABLE else status)
            else:
                value = measure(figure, status)
            reading = scalar(value, numerator, denominator)
            details = {'dimension': {'key': dim_key, 'value': dim}} if dim is not None else {}
            if 'contributing' in groups:
                details['contributingGroupId'] = 'contributing'
            if definition['unit'] == 'count':
                groups['value'] = value
                reading = {'kind': 'count', 'groupId': 'value'}
            if kpi == 'K_SAL_CONV':
                total_orders, sessions = db.execute("""SELECT
                    (SELECT COUNT(*) FROM orders WHERE date(created_at)=?),
                    (SELECT SUM(sessions) FROM web_sessions WHERE date=?)""", (observation, observation)).fetchone()
                orders = aggregate.population(f'{kpi}:orders', spec['entity_id'], day_window(observation, 'order-created'),
                                              'order', {'value': counts_reading(total_orders, status)},
                                              coverage(status, *(['source-gap'] if gaps else [])))
                visits = aggregate.population(f'{kpi}:sessions', spec['entity_id'],
                                              day_window(observation, 'web-session-day'), 'aggregate-input',
                                              {'value': counts_reading(sessions, status) if sessions is not None
                                               else measure(availability=MISSING)},
                                              coverage(status, *(['source-gap'] if gaps else [])))
                reading['inputs'] = [{'populationId': orders, 'groupId': 'value', 'role': 'numerator'},
                                     {'populationId': visits, 'groupId': 'value', 'role': 'denominator'}]
            if kpi == 'K_DIG_CPL_7D':
                spend, leads = db.execute('SELECT SUM(spend_toman), SUM(leads) FROM mkt_daily WHERE date BETWEEN ? AND ?',
                                          (period['startDate'], observation)).fetchone()
                groups = {key: counts_reading(amount, status) if amount is not None else measure(availability=MISSING)
                          for key, amount in (('spend-toman', spend), ('marketing-leads', leads))}
                reading['inputs'] = [{'populationId': identity, 'groupId': 'spend-toman', 'role': 'numerator'},
                                     {'populationId': identity, 'groupId': 'marketing-leads', 'role': 'denominator'}]
            population = aggregate.population(identity, spec['entity_id'], period, grain, groups,
                                              coverage(status, *(['source-gap'] if gaps else [])))
            evaluated = official_evaluation(rule, direction, value['value'], points, dim, observation, calendar, gaps)
            if status != AVAILABLE and evaluated['severity'] != 'undefined':
                evaluated['severity'] = 'unknown'
            result_ids[kpi].append(aggregate.result(identity, kpi, definition, population, reading, evaluated, **details))
    return result_ids


def stage_health(aggregate, stage, rows):
    eligible = {result['metricId']: row['resultId'] for row in rows
                if row['relation'] != 'contextual'
                and 'dimension' not in (result := aggregate.results[row['resultId']])}
    inputs = []
    for metric in PRIMARY_METRICS[stage]:
        if aggregate.definitions[metric]['rule']['kind'] != 'informational':
            inputs.append(eligible[metric])
    severities = [aggregate.results[ref]['evaluation']['severity'] for ref in inputs]
    if not inputs:
        severity, reason = 'undefined', 'no-applicable-primary-evaluations'
    elif 'critical' in severities:
        severity, reason = 'critical', 'critical-primary-evaluation'
    elif 'warning' in severities:
        severity, reason = 'warning', 'warning-primary-evaluation'
    elif all(value == 'normal' for value in severities):
        severity, reason = 'normal', 'all-applicable-primary-evaluations-normal'
    else:
        severity, reason = 'unknown', 'primary-evaluation-unavailable'
    return {'severity': severity, 'reasonCodes': [reason], 'evidenceRefs': inputs}


def bottleneck_result(slow, overdue, period, evidence_refs, *, overdue_partial=False):
    conditions = {'slow': slow, 'hasOverdue': overdue}
    if period is None:
        return {'scope': {'kind': 'stage'}, 'outcome': NA, 'period': None, 'coverage': coverage(NA),
                'reasonCodes': ['criteria-not-applicable'], 'evidenceRefs': [], 'conditions': conditions}
    reasons = [reason for condition, reason in ((slow, 'median-above-stage-target'),
                                               (overdue, 'confirmed-active-overdue')) if condition is True]
    if slow is None:
        reasons.append('median-evaluation-unavailable')
    if overdue is None:
        reasons.append('active-overdue-unconfirmed')
    if not reasons:
        reasons.append('median-within-target-and-no-active-overdue')
    known = sum(condition is not None for condition in conditions.values())
    outcome = 'detected' if True in conditions.values() else 'not-detected' if known == 2 else 'unknown'
    status = PARTIAL if known == 2 and overdue_partial else (MISSING, PARTIAL, AVAILABLE)[known]
    return {'scope': {'kind': 'stage'}, 'outcome': outcome, 'period': period,
            'coverage': coverage(status), 'reasonCodes': reasons,
            'evidenceRefs': evidence_refs, 'conditions': conditions}


def stage_bottleneck(aggregate, stage):
    if stage == 'WF1.5':
        return bottleneck_result(None, None, None, [])
    median_ref = f'{stage}:elapsed-median'
    overdue_ref = f'{stage}:closing:overdue'
    median_severity = aggregate.results[median_ref]['evaluation']['severity']
    slow = {'warning': True, 'normal': False}.get(median_severity)
    closing = aggregate.populations[f'{stage}:closing']
    overdue = closing['groups']['overdue']
    count = overdue['value']
    has_overdue = (count > 0) if count is not None and (count > 0 or overdue['availability'] == AVAILABLE) else None
    return bottleneck_result(slow, has_overdue, closing['period'], [median_ref, overdue_ref],
                             overdue_partial=overdue['availability'] == PARTIAL)


def bottleneck_summary(stages):
    outcomes = [stage['bottlenecks'][0]['outcome'] for stage in stages]
    applicable = sum(outcome != NA for outcome in outcomes)
    assessed = outcomes.count('not-detected') + outcomes.count('detected')
    status = NA if not applicable else AVAILABLE if assessed == applicable else PARTIAL if assessed else MISSING
    value = outcomes.count('detected') if assessed else None
    return {'count': measure(value, status), 'assessedStages': assessed, 'applicableStages': applicable,
            'policyVersion': STAGE_POLICY}


def build_snapshot(db, rules, definitions, files, calendar, observation_day, input_digest, config_digest,
                   cutoff, observation, gaps, record_rows):
    aggregate = Aggregate()
    scopes = owners(files, observation_day)
    cases = case_facts(db)
    official = official_results(db, aggregate, definitions, observation, calendar, gaps)
    workflows = []
    for workflow, kpi in WORKFLOW_KPIS.items():
        stages = []
        own_rules = [rule for rule in rules if rule['workflow_id'] == workflow]
        for rule in own_rules:
            stage = f"{workflow}.{rule['stage_order']}"
            stage_owner = scopes[STAGE_SCOPES[stage]] if stage != 'WF3.1' else {
                'kind': 'unresolved', 'reason': 'first-contact-ownership', 'candidateScopeIds': ['T_DIG', 'T_ENT']}
            scope = stage_owner.get('scopeId', 'ORG')
            stage_sources = CASE_SOURCES[workflow] + (('tickets',) if stage == 'WF1.5' else ())
            stage_gaps = set().union(*(gaps[source] for source in stage_sources))
            rows, availability = stage_cases(db, cases, aggregate, rule, stage, observation, stage_gaps, scope,
                                             record_rows.get(stage))
            direct, contextual = STAGE_KPIS[stage]
            if stage != 'WF1.5':
                contextual = (*contextual, kpi)
            rows.extend({'resultId': result, 'relation': relation}
                        for relation, metrics in (('direct', direct), ('contextual', contextual))
                        for metric in metrics for result in official[metric])
            stages.append({'id': stage, 'label': rule['stage'], 'fromEvent': rule['from_event'],
                           'toEvent': rule['to_event'], 'ownership': stage_owner, 'availability': availability,
                           'participation': 'optional' if stage == 'WF1.5' else
                           'bypassable' if stage in ('WF2.2', 'WF2.3') else 'required',
                           'applicability': 'applicable', 'deadline': deadline_for(rule),
                           'health': stage_health(aggregate, stage, rows),
                           'bottlenecks': [stage_bottleneck(aggregate, stage)],
                           'rows': rows, 'recordSelections': []})
        reading = aggregate.results[kpi]['reading']['observation']
        status = reading['availability']
        if status == AVAILABLE and any(stage['availability'] != AVAILABLE for stage in stages):
            status = PARTIAL
        workflows.append({'id': workflow, 'label': own_rules[0]['name_fa'], 'scopeIds': own_rules[0]['units'].split('→'),
                          'ownership': scopes['ORG'], 'availability': status, 'kpiResultId': kpi,
                          'bottleneckSummary': bottleneck_summary(stages),
                          'stages': stages})
    # The identifier pins source, configuration, and fixture semantics. Published dates belong to the Backend.
    identity = sha256(f'{observation}:{cutoff}:{input_digest}:{config_digest}:{STAGE_POLICY}'.encode()).hexdigest()
    next_day = (date.fromisoformat(observation) + timedelta(days=1)).isoformat()
    return {'snapshot': {'id': f'arka-workflow-{identity}', 'observationDate': observation,
                         'eventCutoffExclusive': f'{next_day}T00:00:00+03:30',
                         'sourceArrivalCutoff': {'kind': 'dataset-drop', 'throughDate': cutoff},
                         'revision': 'restated' if cutoff != observation else 'original'},
            'provenance': {'kind': 'dataset', 'source': 'docs/arka_dataset', 'inputsSha256': input_digest},
            'versions': {'configuration': config_digest, 'organization': sha256(files['org/managers.csv']).hexdigest(),
                         'evaluation': STAGE_POLICY},
            'organizationScopeId': 'ORG', 'freshness': 'current', 'workflows': workflows,
            'definitions': aggregate.definitions, 'populations': aggregate.populations, 'results': aggregate.results}


def build_scenarios(base):
    scenario = deepcopy(base)
    identity = scenario['snapshot']
    scenario['provenance'] = {'kind': 'synthetic', 'scenario': 'display-states', 'baseSnapshotId': identity['id']}
    identity['id'] = 'synthetic-display-states'
    wf1, wf2, wf3 = scenario['workflows']
    display_conditions = ((False, False), (True, None), (None, False), (False, True))
    for stage, (slow, overdue) in zip(wf1['stages'], display_conditions):
        period = stage['bottlenecks'][0]['period']
        stage['bottlenecks'] = [bottleneck_result(slow, overdue, period, [])]
    wf1['bottleneckSummary'] = bottleneck_summary(wf1['stages'])
    picking = wf1['stages'][1]
    picking['health'] = {'severity': 'warning', 'reasonCodes': ['synthetic-display-state'], 'evidenceRefs': []}
    picking['signals'] = measure([{'id': 'synthetic-picking-signal', 'lifecycle': 'ongoing'}])
    for key, value in (('K_WH_PICK_MED', 9), ('K_WH_PICK_12H_PCT', 78)):
        result = scenario['results'][key]
        definition = scenario['definitions'][key]
        result['reading']['observation'] = measure(value)
        result['evaluation'] = {'severity': 'critical' if key == 'K_WH_PICK_MED' else 'warning',
                                'targetDeviation': target_deviation(value, definition['rule']['target'])}
    scenario['populations']['K_WH_PICK_12H_PCT']['groups'].update(
        eligible=measure(100), **{'within-sla': measure(78), 'late': measure(22)})
    bypass = wf2['stages'][1]
    bypass.update(applicability=NA, availability=NA)
    bypass['health'] = {'severity': 'unknown', 'reasonCodes': ['synthetic-display-state'], 'evidenceRefs': []}
    bypass['bottlenecks'] = [bottleneck_result(None, None, None, [])]
    wf2['bottleneckSummary'] = bottleneck_summary(wf2['stages'])
    for row in bypass['rows']:
        if row['relation'] != 'supplementary':
            continue
        result = scenario['results'][row['resultId']]
        population = scenario['populations'][result['populationId']]
        population['coverage'] = coverage(NA)
        population['groups'] = {key: measure(availability=NA) for key in population['groups']}
        if result['reading']['kind'] == 'scalar':
            result['reading']['observation'] = measure(availability=NA)
            result['evaluation'].pop('targetDeviation', None)
            if scenario['definitions'][result['metricId']]['rule']['kind'] == 'target-only':
                result['evaluation']['severity'] = 'unknown'
    first_contact = wf3['stages'][0]
    first_contact.update(freshness='stale')
    first_contact['health'] = {'severity': 'warning', 'reasonCodes': ['synthetic-display-state'], 'evidenceRefs': []}
    daily = scenario['populations']['WF3.1:daily']['groups']
    for key in ('completed', 'eligible', 'within-sla', 'late'):
        daily[key] = measure(0, freshness='stale')
    for key in ('WF3.1:elapsed-median', 'WF3.1:sla'):
        result = scenario['results'][key]
        result['reading']['observation'] = measure(availability=EMPTY, freshness='stale')
        result['evaluation'].pop('targetDeviation', None)
        if key.endswith('median'):
            result['evaluation']['severity'] = 'unknown'
    scenario['populations']['WF3.1:closing']['groups'].update(
        open=measure(2, freshness='stale'), overdue=measure(1, freshness='stale'))
    return {'display-states': scenario}


def payment_failure_rows(db, observation):
    expression, table, predicate = RATIO_COHORTS['K_SAL_PAYFAIL']
    rows = db.execute(f"""
        SELECT order_id, created_at, failed_at, paid_at, cancelled_at, {PAYMENT_OUTCOME_SQL} outcome
        FROM {table} WHERE {predicate} AND ({expression})
    """, {'end': observation})
    return [(row['order_id'], {
        'kind': 'order', 'outcomeCode': row['outcome'], 'contribution': 'numerator',
        'events': record_events(('created', timestamp(row['created_at'])),
                                ('payment_failed', timestamp(row['failed_at'])),
                                ('paid', timestamp(row['paid_at'])),
                                ('cancelled', timestamp(row['cancelled_at']))),
    }) for row in rows]


def supporting_populations(snapshot, record_rows):
    approved = {
        'WF1.1': ('payment-failure', 'K_SAL_PAYFAIL', 'failed-attempt', None),
        'WF1.2': ('late-picking', 'WF1.2:daily:late', 'late', None),
        'WF2.3': ('reopened-complaint', 'WF2.3:reopened:reopened', 'reopened', 1),
        'WF3.2': ('abandoned-lead', 'WF3.2:closing:abandoned', 'abandoned', 5),
    }
    for stage, cases in record_rows.items():
        projection, result, group, limit = approved[stage]
        pin = snapshot['snapshot']['id']
        population = snapshot['results'][result]['populationId']
        count = snapshot['populations'][population]['groups'][group]
        if count['availability'] != AVAILABLE or count['value'] != len(cases):
            raise ValueError(f'Supporting records do not reconcile to {stage} {group}')
        if len({source_id for source_id, _ in cases}) != len(cases) or (limit and limit >= len(cases)):
            raise ValueError(f'Invalid record coverage for {stage} {group}')

        # Use the source key only to order candidates. It is not an input to the public reference.
        ordered = sorted(cases, key=lambda case: case[0])[:limit]
        rows = []
        for index, (_, row) in enumerate(ordered):
            reference = sha256(f'{pin}:{projection}:{index}'.encode()).hexdigest()[:32]
            rows.append({'rowRef': f'wcr-{reference}', **row})
        yield {
            'projectionId': projection,
            'selection': {'snapshotId': pin, 'workflowId': stage.split('.')[0], 'stageId': stage,
                          'resultId': result, 'populationId': population, 'groupId': group},
            'projectionCoverage': 'demo-sample' if limit else 'full-group',
            'aggregateCount': count['value'], 'rows': rows,
        }


def build_fixture():
    files, config_digest = load_inputs()
    calendar = {int(row['day_idx']): row for row in read_csv(files['calendar/calendar_days.csv'])}
    calendar_by_date = {row['date']: row for row in calendar.values()}
    definitions = {row['kpi_id']: row for row in read_csv(files['config/kpi_dictionary.csv'])}
    rules = read_csv(files['config/workflow_definitions.csv'])
    records, gaps, digests = load_drops()
    snapshots = []
    populations = []
    for observation_day, last_drop in PINS:
        observation, cutoff = calendar[observation_day]['date'], calendar[last_drop]['date']
        with closing(sqlite3.connect(':memory:')) as db:
            db.row_factory = sqlite3.Row
            missing = load_reference(db, records, gaps, files, calendar, observation, last_drop)
            record_rows = {stage: [] for stage in RECORD_PINS.get((observation_day, last_drop), ())}
            snapshots.append(build_snapshot(db, rules, definitions, files, calendar_by_date, observation_day,
                                            digests[last_drop], config_digest, cutoff, observation, missing, record_rows))
            if 'WF1.1' in record_rows:
                record_rows['WF1.1'] = payment_failure_rows(db, observation)
            populations.extend(supporting_populations(snapshots[-1], record_rows))
    return snapshots, build_scenarios(snapshots[2]), populations


def encode_populations(populations):
    groups = []
    for population in populations:
        metadata = {key: value for key, value in population.items() if key != 'rows'}
        rows = ',\n'.join(f'        {encode(row)}' for row in population['rows'])
        groups.append(f'    {encode(metadata)[:-1]}, "rows": [\n{rows}\n      ]}}')
    return '{\n  "populations": [\n' + ',\n'.join(groups) + '\n  ]\n}\n'

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true', help='Verify the fixture matches a fresh extraction.')
    args = parser.parse_args()
    snapshots, scenarios, populations = build_fixture()
    rows = ',\n'.join(f'    {encode(snapshot)}' for snapshot in snapshots)
    content = f'{{\n  "snapshots": [\n{rows}\n  ],\n  "scenarios": {encode(scenarios)}\n}}\n'
    for path, output in ((FIXTURE, content), (RECORD_FIXTURE, encode_populations(populations))):
        if args.check:
            if not path.is_file() or input_bytes(path) != output.encode('utf-8'):
                parser.exit(1, f'{path.name} differs from regenerated data.\n')
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(output, encoding='utf-8', newline='\n')
    print(f'{len(snapshots)} dataset snapshots, {len(scenarios)} synthetic scenario, '
          f'{len(populations)} supporting-record populations')


if __name__ == '__main__':
    main()
