import type { AnalyticalAnswer } from './AnalyticalResponse'

const weeklyTotals = 'preview_sales_week_totals'
const dailySales = 'preview_sales_by_day'
const branchSales = 'preview_sales_by_branch'
const overdueOrders = 'preview_overdue_orders_by_stage'
const surveyAvailability = 'preview_delivery_survey_status'
const salesSnapshot = 'arka-preview-2026-09-04'
const operationsSnapshot = 'arka-preview-2026-09-26'

export const weeklySalesAnalysis = {
  metrics: [
    { label: 'فروش هفتهٔ جاری', value: '۳۷۱ میلیون تومان', queryId: weeklyTotals },
    { label: 'فروش هفتهٔ قبل', value: '۳۵۰ میلیون تومان', queryId: weeklyTotals },
    { label: 'تغییر هفتگی', value: '۶٪ افزایش', queryId: weeklyTotals },
  ],
  chart: {
    kind: 'sales-trend',
    queryId: dailySales,
    props: {
      title: 'روند فروش خالص روزانه',
      description: '۷ تا ۱۳ شهریور در برابر ۳۱ مرداد تا ۶ شهریور ۱۴۰۵ · میلیون تومان',
      unit: 'میلیون تومان',
      currentLabel: 'هفتهٔ جاری',
      previousLabel: 'هفتهٔ قبل',
      data: [
        { id: 'sat', day: 'شنبه', current: '51', previous: '48' },
        { id: 'sun', day: 'یکشنبه', current: '54', previous: '51' },
        { id: 'mon', day: 'دوشنبه', current: '50', previous: '49' },
        { id: 'tue', day: 'سه‌شنبه', current: '56', previous: '52' },
        { id: 'wed', day: 'چهارشنبه', current: '52', previous: '50' },
        { id: 'thu', day: 'پنجشنبه', current: '53', previous: '48' },
        { id: 'fri', day: 'جمعه', current: '55', previous: '52' },
      ],
    },
  },
  evidence: [
    {
      queryId: weeklyTotals,
      title: 'فروش خالص و تغییر هفتگی',
      source: 'دفتر فروش و مرجوعی آرکا',
      scope: 'آرکا · همهٔ کانال‌های فروش',
      period: '۷ تا ۱۳ شهریور و ۳۱ مرداد تا ۶ شهریور ۱۴۰۵',
      snapshot: salesSnapshot,
      version: 'preview-1',
    },
    {
      queryId: dailySales,
      title: 'فروش خالص به تفکیک روز',
      source: 'دفتر فروش و مرجوعی آرکا',
      scope: 'آرکا · همهٔ کانال‌های فروش',
      period: '۷ تا ۱۳ شهریور و ۳۱ مرداد تا ۶ شهریور ۱۴۰۵',
      snapshot: salesSnapshot,
      version: 'preview-1',
    },
  ],
} satisfies AnalyticalAnswer

export const branchSalesAnalysis = {
  chart: {
    kind: 'branch-sales',
    queryId: branchSales,
    props: {
      title: 'فروش خالص شعب در برابر هدف مشترک',
      description: '۷ تا ۱۳ شهریور ۱۴۰۵ · میلیون تومان',
      unit: 'میلیون تومان',
      target: '120',
      targetLabel: 'هدف هفتگی',
      data: [
        { code: 'AR-N', name: 'شمال', sales: '126' },
        { code: 'AR-W', name: 'غرب', sales: '108' },
        { code: 'AR-C', name: 'مرکز', sales: null },
      ],
    },
  },
  limitations: ['فروش شعبهٔ مرکز برای این دوره ثبت نشده است. این شعبه در مقایسه با هدف ارزیابی نشده است.'],
  evidence: [{
    queryId: branchSales,
    title: 'فروش خالص هر شعبه و هدف مشترک',
    source: 'دفتر فروش شعب و برنامهٔ اهداف فروش',
    scope: 'آرکا · شعب شمال، غرب و مرکز',
    period: '۷ تا ۱۳ شهریور ۱۴۰۵',
    snapshot: salesSnapshot,
    version: 'preview-1',
  }],
} satisfies AnalyticalAnswer

export const overdueOrderAnalysis = {
  metrics: [{ label: 'سفارش‌های خارج از موعد', value: '۲۴ سفارش', queryId: overdueOrders }],
  table: {
    caption: 'سفارش‌های خارج از موعد به تفکیک مرحلهٔ جاری',
    columns: ['مرحلهٔ جاری', 'تعداد سفارش', 'بیشترین تأخیر (ساعت)', 'واحد مسئول پیگیری'],
    rows: [
      { label: 'جمع‌آوری انبار', values: ['۱۷', '۱۹', 'انبار مرکزی'] },
      { label: 'انتظار برای ارسال', values: ['۵', '۱۱', 'تیم ارسال'] },
      { label: 'در مسیر تحویل', values: ['۲', '۴', 'تیم ارسال'] },
    ],
    queryId: overdueOrders,
  },
  recommendations: [
    'ابتدا سفارش‌های دارای موعد تحویل امروز را از صف جمع‌آوری جدا کنید.',
    'از سرپرست انبار زمان آماده‌سازی سفارش‌های باقی‌مانده را بپرسید.',
  ],
  evidence: [{
    queryId: overdueOrders,
    title: 'سفارش‌های باز با موعد سپری‌شده',
    source: 'سوابق سفارش، انبار و ارسال',
    scope: 'آرکا · عملیات سفارش تا تحویل',
    period: 'سفارش‌های باز تا پایان ۴ مهر ۱۴۰۵',
    snapshot: operationsSnapshot,
    version: 'preview-1',
  }],
} satisfies AnalyticalAnswer

export const deliverySurveyAnalysis = {
  limitations: ['خروجی نظرسنجی تحویل ۴ مهر ۱۴۰۵ هنوز نرسیده است. امتیاز رضایت و مقایسهٔ شعب برای آن روز در دسترس نیست.'],
  evidence: [{
    queryId: surveyAvailability,
    title: 'وضعیت دریافت نظرسنجی تحویل',
    source: 'سوابق دریافت خروجی نظرسنجی مشتری',
    scope: 'آرکا · پشتیبانی مشتری و تحویل سفارش',
    period: '۴ مهر ۱۴۰۵',
    snapshot: operationsSnapshot,
    version: 'preview-1',
  }],
} satisfies AnalyticalAnswer
