import { formatDuration } from '../../shared/design-system/format/format-duration'
import type { Measure, MetricDefinition, ObservationPeriod, Population, WorkflowStageId } from './workflow-control-model'
import { availabilityLabels } from './WorkflowSlaRadial'

const numberFormats = [0, 1, 2, 3, 4, 5, 6].map((maximumFractionDigits) =>
  new Intl.NumberFormat('fa-IR', { maximumFractionDigits }))

export function readingText(value: number, unit: MetricDefinition['unit'], precision: number) {
  return unit === 'hours' ? formatDuration(value) ?? '—' :
    (numberFormats[precision] ?? numberFormats[2]).format(value)
}

export function measureText(measure: Measure<number>, unit: MetricDefinition['unit'] = 'count', precision = 0) {
  if (measure.value === null) return availabilityLabels[measure.availability]
  const text = readingText(measure.value, unit, precision)
  return measure.availability === 'partial' ? `${text} · ${availabilityLabels.partial}` : text
}

const grainUnits: Record<Population['grain'], string> = {
  order: 'سفارش', 'order-event': 'رویداد سفارش', ticket: 'تیکت', 'ticket-event': 'رویداد تیکت',
  lead: 'سرنخ', opportunity: 'فرصت', 'aggregate-input': 'مورد',
}

export function metricUnit(unit: MetricDefinition['unit'], grain: Population['grain']) {
  switch (unit) {
    case 'count': return grainUnits[grain]
    case 'percent': return '٪'
    case 'days': return 'روز'
    case 'thousand-toman': return 'هزار تومان'
    case 'million-toman': return 'میلیون تومان'
    case 'hours': return undefined // The duration text includes its units.
  }
}

const observations: Readonly<Record<string, string>> = {
  'order-created': 'سفارش‌های ثبت‌شده',
  'order-and-session-day': 'سفارش‌ها و نشست‌های ثبت‌شده در روز',
  'web-session-day': 'نشست‌های وب ثبت‌شده در روز',
  paid: 'پرداخت‌های موفق',
  picked: 'سفارش‌های جمع‌آوری‌شده',
  'handed-over': 'سفارش‌های تحویل‌شده به ارسال',
  handed_over: 'سفارش‌های تحویل‌شده به ارسال',
  delivered: 'سفارش‌های تحویل‌شده به مشتری',
  'ticket-created': 'تیکت‌های ثبت‌شده',
  'first-response': 'تیکت‌های دارای پاسخ اول',
  first_response: 'تیکت‌های دارای پاسخ اول',
  inspected: 'تیکت‌های بازرسی‌شده',
  resolved: 'شکایت‌های حل‌شده',
  'resolved-without-inspection': 'حل مشاهده‌شده بدون بازرسی',
  'route-unverified-at-resolution': 'مسیر نامشخص هنگام حل',
  'reopened-after-observed-resolution': 'بازگشایی پس از حل ثبت‌شده',
  'first-contact': 'سرنخ‌های دارای تماس اول',
  first_contact: 'سرنخ‌های دارای تماس اول',
  'lead-created-with-24-hours-of-observation': 'سرنخ‌های ثبت‌شده با فرصت مشاهدهٔ کامل ۲۴ساعته',
  'paid-acquisition-day': 'جذب از تبلیغات پولی',
  qualified: 'سرنخ‌های واجد شرایط‌شده',
  proposal_sent: 'پیشنهادهای ارسال‌شده',
  'won/lost': 'فرصت‌های بسته‌شده با برد یا باخت',
  closed: 'سرنخ‌های بسته‌شده',
  'contract-win': 'قراردادهای ثبت‌شده',
  'warehouse-backlog': 'سفارش‌های پرداخت‌شده در انتظار جمع‌آوری',
  'complaint-backlog': 'شکایت‌های باز',
  'proposal-backlog': 'پیشنهادهای ارسال‌شده و بسته‌نشده',
  'start-of-business-day': 'کار فعال در آغاز روز',
  'end-of-business-day': 'وضعیت جمعیت در پایان روز',
  'stage-entry': 'ورودهای ثبت‌شده به مرحله',
  'cancelled-before-completion': 'لغو پیش از تکمیل مرحله',
  'terminal-before-completion': 'خروج معتبر پیش از تکمیل مرحله',
  'abandonment-deadline': 'خروج در روز عبور از مرز ۱۴ روز بدون پیشرفت',
  'observed-later-progression': 'پیشرفت مشاهده‌شده پس از رهاشدن',
}

export function populationLabel(period: ObservationPeriod, grain: Population['grain']) {
  return observations[period.basis] ?? grainUnits[grain]
}

export const metricDescriptions: Readonly<Record<string, string>> = {
  K_SAL_PAYFAIL: 'سهم سفارش‌های ثبت‌شده با دست‌کم یک رخداد پرداخت ناموفق از سفارش‌های مشمول.',
  K_SAL_PAYFAIL_BY_CH: 'سهم سفارش‌های دارای رخداد پرداخت ناموفق از سفارش‌های مشمول همان کانال.',
  K_WH_PICK_MED: 'میانهٔ فاصلهٔ پرداخت موفق تا جمع‌آوری سفارش، بر پایهٔ تاریخ جمع‌آوری.',
  K_OPS_PICK_MED: 'میانهٔ فاصلهٔ پرداخت موفق تا جمع‌آوری در دامنهٔ ثبت‌شدهٔ واحد عملیات.',
  K_WH_PICK_12H_PCT: 'سهم سفارش‌های جمع‌آوری‌شده ظرف ۱۲ ساعت از پرداخت موفق.',
  K_WH_BACKLOG: 'سفارش‌های پرداخت‌شده که در مشاهدهٔ تاریخی ساعت ۲۲ هنوز در صف جمع‌آوری بودند.',
  K_SHP_HANDOVER_MED: 'میانهٔ فاصلهٔ جمع‌آوری سفارش تا تحویل آن به ارسال.',
  K_SHP_ONTIME: 'سهم تحویل‌های به‌موقع در جمعیت تحویل‌های مشمول تیم ارسال.',
  K_SHP_ONTIME_BY_CITY: 'سهم تحویل‌های به‌موقع در جمعیت مشمول همان شهر.',
  K_SHP_DELIV_DAYS_MED: 'میانهٔ فاصلهٔ پرداخت تا تحویل به مشتری در دامنهٔ رسمی.',
  K_RSP_TICKETS_BY_CAT: 'تعداد تیکت‌های ثبت‌شدهٔ تیم پاسخ‌گویی در این دسته، شامل تماس‌های پیش از تحویل.',
  K_RSP_FRT_MED: 'میانهٔ زمان ثبت تیکت تا پاسخ اول در جمعیت تیم پاسخ‌گویی.',
  K_CMP_BACKLOG: 'تعداد پرونده‌های باز تیم شکایات در مشاهدهٔ تاریخی ساعت ۲۲.',
  K_WH_INSPECT_MED: 'میانهٔ فاصلهٔ پاسخ اول تا بازرسی در جمعیت گسترده‌تر مرجوعی و کالای معیوب انبار.',
  K_CMP_RES_MED: 'میانهٔ فاصلهٔ ثبت شکایت تا حل آن در جمعیت رسمی تیم شکایات.',
  K_CMP_RES_48H_PCT: 'سهم شکایت‌های مشمول که ظرف ۴۸ ساعت از ثبت حل شده‌اند.',
  K_ENT_FC_SLA: 'سهم نخستین تماس‌های مشمول که ظرف ۲۴ ساعت از ثبت سرنخ انجام شده‌اند.',
  K_DIG_LEADS: 'تعداد سرنخ‌های حاصل از تبلیغات پولی در دامنهٔ بازاریابی دیجیتال.',
  K_DIG_CPL_7D: 'هزینهٔ تبلیغات به ازای هر سرنخ حاصل از جذب پولی در پنجرهٔ هفت‌روزه.',
  K_ENT_PIPELINE: 'پیشنهادهای ارسال‌شده که در پایان روز هنوز بسته نشده‌اند، با خط مبنای همان روز هفته.',
  K_ENT_WINRATE_30D: 'سهم موارد برد از همهٔ سرنخ‌های مشمول و بسته‌شده در پنجرهٔ ۳۰روزه.',
  K_ENT_CONTRACT_MTD: 'ارزش قراردادهای ثبت‌شده از آغاز ماه تا روز مرجع.',
  K_WF1_SLA: 'سهم سفارش‌های تحویل‌شده که هر چهار شرط پرداخت، جمع‌آوری، ارسال و تحویل را رعایت کرده‌اند.',
  K_WF2_SLA: 'سهم شکایت‌های مشمول که ظرف ۴۸ ساعت از ثبت تا حل تکمیل شده‌اند.',
  K_WF3_SLA_7D: 'سهم سرنخ‌های بسته‌شده در هفت روز که شروط تماس اول، ارسال پیشنهاد و بستن را رعایت کرده‌اند.',
  'stage.sla': 'سهم تکمیل‌های معتبر در مهلت از تکمیل‌هایی که شواهد لازم برای ارزیابی دارند.',
  'stage.overdue': 'موارد فعال مرحله که مهلتشان در برش مشاهده گذشته است.',
  'stage.open-age-median': 'میانهٔ زمان سپری‌شده از ورود موارد فعال تا برش مشاهده.',
  'stage.failed-unpaid': 'سفارش‌های دارای رخداد پرداخت ناموفق که در برش مشاهده همچنان پرداخت نشده‌اند.',
  'stage.unknown-unpaid': 'سفارش‌های پرداخت‌نشده با وضعیت ادامهٔ نامعلوم در برش مشاهده.',
  'stage.reopened': 'شکایت‌های دارای حل ثبت‌شده که در این روز دوباره باز شده‌اند.',
  'stage.reopened-pending': 'شکایت‌های بازگشایی‌شده بدون نتیجهٔ بعدیِ تأییدشده در برش مشاهده.',
  'stage.abandoned': 'سرنخ‌های رهاشده در برش مشاهده بر پایهٔ ۱۴ روز بدون پیشرفت.',
  'stage.historical-abandonment': 'موارد دارای سابقهٔ رهاشدن پیش از پیشرفت مشاهده‌شده.',
  'stage.entry-cohort-contact': 'سهم تماس در ۲۴ ساعت از گروه ثبت با پنجرهٔ کامل مشاهده.',
}

export const stageTiming: Record<WorkflowStageId, { completion: string; interval: string; active: string }> = {
  'WF1.1': { completion: 'پرداخت‌های موفق', interval: 'ثبت سفارش تا پرداخت موفق', active: 'سفارش‌های فعال در انتظار پرداخت' },
  'WF1.2': { completion: 'جمع‌آوری‌های تکمیل‌شده', interval: 'پرداخت موفق تا جمع‌آوری', active: 'سفارش‌های فعال در انتظار جمع‌آوری' },
  'WF1.3': { completion: 'تحویل‌های انجام‌شده به ارسال', interval: 'جمع‌آوری تا تحویل به ارسال', active: 'سفارش‌های جمع‌آوری‌شده در انتظار ارسال' },
  'WF1.4': { completion: 'تحویل‌های تکمیل‌شده به مشتری', interval: 'تحویل به ارسال تا تحویل به مشتری', active: 'سفارش‌های در مسیر تحویل' },
  'WF1.5': { completion: 'تیکت‌های معتبر پیگیری پس از تحویل', interval: 'تحویل تا ثبت تماس پیگیری', active: '' },
  'WF2.1': { completion: 'پاسخ‌های اول ثبت‌شده', interval: 'ثبت شکایت تا پاسخ اول', active: 'شکایت‌های فعال در انتظار پاسخ اول' },
  'WF2.2': { completion: 'بازرسی‌های تکمیل‌شده', interval: 'پاسخ اول تا بازرسی در مسیر مشمول', active: 'شکایت‌های تأییدشده در انتظار بازرسی' },
  'WF2.3': { completion: 'حل‌های معتبر پس از بازرسی', interval: 'بازرسی تا حل معتبر همان نوبت', active: 'شکایت‌های فعال پس از بازرسی' },
  'WF3.1': { completion: 'تماس‌های اول ثبت‌شده', interval: 'ثبت سرنخ تا تماس اول', active: 'سرنخ‌های فعال بدون تماس اول' },
  'WF3.2': { completion: 'احرازهای صلاحیت تکمیل‌شده', interval: 'تماس اول تا احراز صلاحیت', active: 'سرنخ‌های فعال در انتظار احراز صلاحیت' },
  'WF3.3': { completion: 'پیشنهادهای ارسال‌شده', interval: 'احراز صلاحیت تا ارسال پیشنهاد', active: 'سرنخ‌های واجد شرایط در انتظار پیشنهاد' },
  'WF3.4': { completion: 'فرصت‌های بسته‌شده', interval: 'ارسال پیشنهاد تا ثبت برد یا باخت', active: 'فرصت‌های باز پس از ارسال پیشنهاد' },
}

export const groupLabels: Readonly<Record<string, string>> = {
  'failed-attempt': 'دارای رخداد پرداخت ناموفق',
  'failed-then-paid': 'پرداخت موفق پس از رخداد ناموفق',
  'cancelled-unpaid': 'لغو و پرداخت‌نشده',
  'continuation-unverified': 'ادامهٔ پرداخت تأییدنشده',
  'other-observed-payment': 'سایر پرداخت‌های مشاهده‌شده',
  'within-sla': 'در مهلت',
  late: 'پس از مهلت',
  eligible: 'کل موارد مشمول',
  other: 'سایر موارد مشمول',
  won: 'برد',
}

export function dimensionLabel(value: string) {
  if (value === 'app') return 'اپلیکیشن'
  if (value === 'web') return 'وب'
  if (value === 'marketplace') return 'بازارگاه'
  return value
}
