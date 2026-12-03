import { KpiCard } from '../../shared/design-system/patterns/kpi/KpiCard'
import type { KpiCardProps } from '../../shared/design-system/patterns/kpi/KpiCard'
import { KpiCardRow } from '../../shared/design-system/patterns/kpi/KpiCardRow'
import './kpi-card-specimen.css'

const specimens = {
  K_ORG_REV_MTD_ATTAIN: {
    title: 'تحقق هدف درآمد از ابتدای ماه',
    unit: 'درصد',
    value: { kind: 'available', text: '۱۱۲٫۴', numeric: 112.4 },
    comparison: {
      variant: 'target',
      target: { text: '۱۰۰٫۰', numeric: 100 },
      showProgress: true,
      context: 'در مقایسه با هدف تناسبی ماه',
      status: 'healthy',
    },
  },
  K_ORG_ONTIME: {
    title: 'تحویل به‌موقع',
    unit: 'درصد',
    value: { kind: 'available', text: '۸۸٫۶', numeric: 88.6 },
    comparison: {
      variant: 'threshold',
      direction: 'higher',
      target: { text: '۹۵٫۰', numeric: 95 },
      warning: { text: '۹۰٫۰', numeric: 90 },
      critical: { text: '۸۵٫۰', numeric: 85 },
      status: 'warning',
    },
  },
  K_ORG_NET_REV: {
    title: 'درآمد خالص روزانه (فروش آنلاین + قرارداد سازمانی − بازپرداخت)',
    unit: 'میلیون تومان',
    value: { kind: 'available', text: '−۱۵٫۴', numeric: -15.4 },
    comparison: {
      variant: 'baseline',
      baseline: { text: '۷۰٫۰' },
      deviation: '۱۲۲٫۰٪ کاهش',
      history: {
        values: [62, 82, null, 67.4, 2, -15.4],
        label: 'درآمد خالص شش روز به‌ترتیب از قدیم به جدید: ۶۲٫۰، ۸۲٫۰، ثبت نشده، ۶۷٫۴، ۲٫۰ و منفی ۱۵٫۴ میلیون تومان.',
      },
      status: 'critical',
    },
    corrected: true,
  },
  K_ENT_CONTRACT_MTD: {
    title: 'ارزش قراردادهای امضاشده از ابتدای ماه',
    unit: 'میلیون تومان',
    value: { kind: 'available', text: '۱٬۲۸۵٫۰' },
    comparison: { variant: 'informational', context: 'از ابتدای ماه تا تاریخ مرجع' },
  },
  K_OPS_PICK_MED: {
    title: 'میانهٔ زمان جمع‌آوری سفارش در واحد عملیات',
    unit: 'ساعت',
    value: { kind: 'available', text: '۶٫۲۰', numeric: 6.2 },
    comparison: {
      variant: 'threshold',
      direction: 'lower',
      target: { text: '۴٫۰۰', numeric: 4 },
      warning: { text: '۵٫۰۰', numeric: 5 },
      critical: { text: '۸٫۰۰', numeric: 8 },
      status: 'warning',
    },
  },
  K_WH_DAMAGE_RATE: {
    title: 'نرخ کالای معیوب نسبت به سفارش‌های تحویل‌شده',
    unit: 'درصد',
    value: { kind: 'available', text: '۰٫۰۰', numeric: 0 },
    comparison: {
      variant: 'threshold',
      direction: 'lower',
      target: { text: '۰٫۸۰', numeric: 0.8 },
      warning: { text: '۲٫۲۰', numeric: 2.2 },
      critical: { text: '۳٫۰۰', numeric: 3 },
      status: 'healthy',
    },
  },
  K_ORG_ORDERS: {
    title: 'تعداد سفارش ثبت‌شده',
    unit: 'عدد',
    value: { kind: 'available', text: '۰' },
    comparison: { variant: 'baseline', status: 'unavailable' },
  },
  K_DIG_SPEND: {
    title: 'هزینهٔ تبلیغات روزانه',
    unit: 'میلیون تومان',
    value: { kind: 'missing' },
    comparison: { variant: 'informational', context: 'هزینهٔ کانال‌های تبلیغات پولی در تاریخ مرجع' },
  },
  K_ORG_CSAT: {
    title: 'رضایت مشتری',
    unit: 'از ۵',
    value: { kind: 'unavailable' },
    comparison: {
      variant: 'threshold',
      direction: 'higher',
      target: { text: '۴٫۳۰', numeric: 4.3 },
      warning: { text: '۳٫۹۰', numeric: 3.9 },
      critical: { text: '۳٫۷۰', numeric: 3.7 },
      status: 'unavailable',
    },
  },
  K_ORG_FRT_MED: {
    title: 'میانهٔ زمان پاسخ اول پشتیبانی (خط اول: تیکت‌های تیم پاسخ‌گویی)',
    unit: 'ساعت',
    value: { kind: 'not-computable' },
    comparison: {
      variant: 'threshold',
      direction: 'lower',
      target: { text: '۲٫۰۰', numeric: 2 },
      warning: { text: '۳٫۰۰', numeric: 3 },
      critical: { text: '۵٫۰۰', numeric: 5 },
      status: 'unavailable',
    },
  },
} satisfies Record<string, KpiCardProps>

type SpecimenId = keyof typeof specimens

const mainRow = [
  'K_ORG_REV_MTD_ATTAIN', 'K_ORG_ONTIME', 'K_ORG_NET_REV', 'K_ENT_CONTRACT_MTD',
] as const satisfies readonly SpecimenId[]
const compactRow = [
  'K_OPS_PICK_MED', 'K_WH_DAMAGE_RATE', 'K_ORG_ORDERS',
] as const satisfies readonly SpecimenId[]

const rows: readonly { label: string; ids: readonly SpecimenId[] }[] = [
  { label: 'چهار کارت: هدف، آستانه، خط مبنا و اطلاعاتی', ids: mainRow },
  { label: 'سه کارت: جهت مطلوب کاهشی، مقدار صفر و خط مبنای ناموجود', ids: compactRow },
  { label: 'دو کارت: دادهٔ ثبت‌نشده و دادهٔ ناموجود', ids: ['K_DIG_SPEND', 'K_ORG_CSAT'] },
  { label: 'یک کارت: عنوان بلند و مقدار غیرقابل محاسبه', ids: ['K_ORG_FRT_MED'] },
  { label: 'چند ردیف با ردیف پایانی ناقص', ids: [...mainRow, ...compactRow] },
]

export function KpiCardSpecimen() {
  return (
    <div className="lab-kpi-specimen">
      <p>این مقادیر فقط برای بررسی کارت هستند و نتیجهٔ واقعی کسب‌وکار نیستند.</p>
      {rows.map(({ label, ids }) => (
        <section key={label} className="lab-kpi-example">
          <h3>{label}</h3>
          <KpiCardRow>
            {ids.map((id) => <KpiCard key={id} {...specimens[id]} />)}
          </KpiCardRow>
        </section>
      ))}
    </div>
  )
}
