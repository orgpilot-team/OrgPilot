import type { DecisionImpactEntry } from './DecisionImpactItem'

// AR-D-102 appears in Decision Worklist. The AR-D-H records represent fictional historical confirmed decisions.
export const decisionImpactTestData: readonly DecisionImpactEntry[] = [
  {
    id: 'AR-D-H01',
    title: 'بازآرایی نوبت ارسال سفارش‌های شهری',
    scope: 'تیم ارسال',
    outcome: 'improved',
    execution: 'Executed',
    measurement: {
      start: '2026-11-16', period: '۵ روز پس از اجرا', latest: '2026-11-21',
      baselineWindow: { from: '2026-11-12', to: '2026-11-15' },
      postWindow: { from: '2026-11-16', to: '2026-11-20' },
    },
    kpi: {
      name: 'نرخ تحویل به‌موقع', unit: 'درصد', direction: 'higher',
      baseline: 87, observed: 94, target: { operator: 'atLeast', threshold: 93 },
      change: { value: 7, unit: 'واحد درصد' }, achievement: 'met',
      observations: [
        { date: '2026-11-12', value: 85 },
        { date: '2026-11-13', value: 86 },
        { date: '2026-11-14', value: 88 },
        { date: '2026-11-15', value: 89 },
        { date: '2026-11-16', value: 91 },
        { date: '2026-11-17', value: 93 },
        { date: '2026-11-18', value: 94 },
        { date: '2026-11-19', value: 95 },
        { date: '2026-11-20', value: 97 },
      ],
    },
    guardrail: {
      name: 'میانگین اضافه‌کاری روزانهٔ تیم ارسال', unit: 'ساعت',
      condition: { operator: 'atMost', threshold: 6 }, observed: 7, compliance: 'unmet',
    },
    methodology: {
      method: 'مقایسهٔ میانگین روزانه در دو بازه برای مسیرهای شهری یکسان',
      evidence: 'گزارش روزانهٔ تحویل و دفتر ثبت ساعات تیم ارسال',
      coverage: 'هر ۹ روز ثبت شده است.',
      limitations: 'این مقایسه فقط مسیرهای شهری را پوشش می‌دهد. گروه کنترل در دسترس نبود.',
      isolation: 'تفکیک اثر با این روش بررسی نشد.',
    },
    history: [
      { date: '2026-11-18', outcome: 'too_early', observed: null, explanation: 'فقط دو روز کامل ثبت شده بود.' },
      { date: '2026-11-21', outcome: 'improved', observed: 94, explanation: 'هدف تحویل محقق شد. اضافه‌کاری از سقف مجاز گذشت.' },
    ],
  },
  {
    id: 'AR-D-H02',
    title: 'بازبینی نوبت آماده‌سازی سفارش‌های فوری',
    scope: 'تیم انبار',
    outcome: 'improved',
    execution: 'Executed',
    measurement: {
      start: '2026-11-19', period: '۵ روز پس از اجرا', latest: '2026-11-24',
      baselineWindow: { from: '2026-11-14', to: '2026-11-18' },
      postWindow: { from: '2026-11-19', to: '2026-11-23' },
    },
    kpi: {
      name: 'میانهٔ زمان آماده‌سازی سفارش', unit: 'دقیقه', direction: 'lower',
      baseline: 18, observed: 14, target: { operator: 'atMost', threshold: 12 },
      change: { value: -4, unit: 'دقیقه' }, achievement: 'unmet',
    },
    guardrail: {
      name: 'نرخ خطای بسته‌بندی', unit: 'درصد',
      condition: { operator: 'atMost', threshold: 2 }, observed: 1.6, compliance: 'met',
    },
    methodology: {
      method: 'مقایسهٔ میانهٔ زمان آماده‌سازی سفارش‌های فوری در دو بازه',
      evidence: 'خلاصهٔ ثبت سفارش‌های فوری و کنترل بسته‌بندی انبار',
      coverage: 'هر دو بازه کامل‌اند. فقط مقدارهای تجمیعی در دسترس‌اند.',
      limitations: 'اندازهٔ سفارش‌ها در دو بازه یکسان نبود.',
      isolation: 'تفکیک اثر با این روش بررسی نشد.',
    },
    history: [
      { date: '2026-11-24', outcome: 'improved', observed: 14, explanation: 'زمان آماده‌سازی کاهش یافت. میانه هنوز بالاتر از هدف ۱۲ دقیقه بود.' },
    ],
  },
  {
    id: 'AR-D-H03',
    title: 'تغییر زمان پیگیری پیشنهادهای فروش سازمانی',
    scope: 'تیم فروش سازمانی',
    outcome: 'worsened',
    execution: 'Executed',
    measurement: {
      start: '2026-11-23', period: '۵ روز پس از اجرا', latest: '2026-11-28',
      baselineWindow: { from: '2026-11-18', to: '2026-11-22' },
      postWindow: { from: '2026-11-23', to: '2026-11-27' },
    },
    kpi: {
      name: 'نرخ پاسخ به پیگیری فروش', unit: 'درصد', direction: 'higher',
      baseline: 31, observed: 26, target: { operator: 'atLeast', threshold: 35 },
      change: { value: -5, unit: 'واحد درصد' }, achievement: 'unmet',
    },
    guardrail: {
      name: 'نرخ انصراف از دریافت پیام', unit: 'درصد',
      condition: { operator: 'atMost', threshold: 3 }, observed: 2.2, compliance: 'met',
    },
    methodology: {
      method: 'مقایسهٔ نسبت پاسخ به پیام‌های پیگیری در دو بازه',
      evidence: 'گزارش پاسخ‌ها و درخواست‌های انصراف در سامانهٔ فروش',
      coverage: 'ارسال و پاسخ برای هر دو بازه ثبت شده است.',
      limitations: 'ترکیب مشتریان در دو بازه تفاوت داشت.',
      isolation: 'تفکیک اثر با این روش بررسی نشد.',
    },
    history: [
      { date: '2026-11-28', outcome: 'worsened', observed: 26, explanation: 'نرخ پاسخ ۵ واحد درصد کمتر از مقدار پایه ثبت شد.' },
    ],
  },
  {
    id: 'AR-D-H04',
    title: 'دسته‌بندی درخواست‌های مرجوعی پیش از بررسی',
    scope: 'تیم شکایات و مرجوعی',
    outcome: 'no_change',
    execution: 'Executed',
    measurement: {
      start: '2026-11-25', period: '۴ روز پس از اجرا', latest: '2026-11-29',
      baselineWindow: { from: '2026-11-21', to: '2026-11-24' },
      postWindow: { from: '2026-11-25', to: '2026-11-28' },
    },
    kpi: {
      name: 'میانهٔ زمان بررسی مرجوعی', unit: 'ساعت', direction: 'lower',
      baseline: 20, observed: 20, target: { operator: 'atMost', threshold: 16 },
      change: { value: 0, unit: 'ساعت' }, achievement: 'unmet',
    },
    guardrail: {
      name: 'نرخ بازگشایی درخواست', unit: 'درصد',
      condition: { operator: 'atMost', threshold: 5 }, observed: 4, compliance: 'met',
    },
    methodology: {
      method: 'مقایسهٔ میانهٔ زمان بررسی درخواست‌های ثبت‌شده در هر بازه',
      evidence: 'خلاصهٔ بررسی درخواست‌های مرجوعی',
      coverage: 'هر دو بازه کامل‌اند.',
      limitations: 'این سنجش فقط درخواست‌های بسته‌شده را پوشش می‌دهد.',
      isolation: 'تفکیک اثر با این روش بررسی نشد.',
    },
    history: [
      { date: '2026-11-29', outcome: 'no_change', observed: 20, explanation: 'مقدار ثبت‌شده در هر دو بازه ۲۰ ساعت بود.' },
    ],
  },
  {
    id: 'AR-D-102',
    title: 'تنظیم پوشش ساعات پرترافیک پشتیبانی',
    scope: 'واحد پشتیبانی مشتری',
    outcome: 'too_early',
    execution: 'InProgress',
    measurement: {
      start: null, period: '۵ روز کاری پس از تغییر شیفت', latest: null,
      baselineWindow: { from: '2026-12-03', to: '2026-12-07' }, postWindow: null,
    },
    kpi: {
      name: 'میانهٔ زمان اولین پاسخ', unit: 'دقیقه', direction: 'lower',
      baseline: 41, observed: null, target: { operator: 'atMost', threshold: 30 },
      change: null, achievement: 'pending',
    },
    guardrail: {
      name: 'رضایت مشتری', unit: 'از ۵',
      condition: { operator: 'atLeast', threshold: 4 }, observed: null, compliance: 'pending',
    },
    methodology: {
      method: 'مقایسهٔ زمان اولین پاسخ در بازهٔ پرترافیک پیش و پس از تغییر شیفت',
      evidence: 'گزارش پاسخ‌گویی پشتیبانی و سابقهٔ اقدام استقرار پوشش جدید (AR-A-202)',
      coverage: 'فقط دادهٔ پایه در دسترس است.',
      limitations: 'آغاز دوره به تکمیل استقرار پوشش جدید بستگی دارد.',
      isolation: 'هنوز بررسی نشده است.',
    },
    history: [],
  },
  {
    id: 'AR-D-H05',
    title: 'یکپارچه‌سازی کنترل نشانی پیش از ارسال',
    scope: 'تیم ارسال',
    outcome: 'too_early',
    execution: 'Executed',
    measurement: {
      start: '2026-12-09', period: '۵ روز پس از اجرا', latest: '2026-12-11',
      baselineWindow: { from: '2026-12-04', to: '2026-12-08' },
      postWindow: { from: '2026-12-09', to: '2026-12-10' },
    },
    kpi: {
      name: 'نرخ برگشت به‌دلیل نشانی ناقص', unit: 'درصد', direction: 'lower',
      baseline: 4.2, observed: null, target: { operator: 'atMost', threshold: 3 },
      change: null, achievement: 'pending',
    },
    guardrail: {
      name: 'میانهٔ زمان پردازش سفارش', unit: 'دقیقه',
      condition: { operator: 'atMost', threshold: 20 }, observed: null, compliance: 'pending',
    },
    methodology: {
      method: 'مقایسهٔ نرخ برگشت سفارش در دو بازهٔ پنج‌روزه',
      evidence: 'دفتر ثبت شروع کنترل نشانی و گزارش برگشت سفارش',
      coverage: '۲ روز از ۵ روز پس از اجرا ثبت شده است.',
      limitations: 'ارزیابی نهایی پس از تکمیل داده‌های دوره انجام می‌شود.',
      isolation: 'هنوز بررسی نشده است.',
    },
    history: [
      { date: '2026-12-11', outcome: 'too_early', observed: null, explanation: 'بررسی پوشش داده، دو روز کامل را تأیید کرد.' },
    ],
  },
  {
    id: 'AR-D-H06',
    title: 'بازبینی الگوی ثبت درخواست‌های پشتیبانی',
    scope: 'تیم پاسخ‌گویی',
    outcome: 'insufficient_data',
    execution: 'Executed',
    measurement: {
      start: '2026-11-28', period: '۵ روز پس از اجرا', latest: '2026-12-03',
      baselineWindow: { from: '2026-11-23', to: '2026-11-27' },
      postWindow: { from: '2026-11-28', to: '2026-12-02' },
    },
    kpi: {
      name: 'نرخ ثبت کامل درخواست‌ها', unit: 'درصد', direction: 'higher',
      baseline: 76, observed: null, target: { operator: 'atLeast', threshold: 90 },
      change: null, achievement: 'unavailable',
    },
    guardrail: {
      name: 'میانهٔ زمان ثبت درخواست', unit: 'دقیقه',
      condition: { operator: 'atMost', threshold: 3 }, observed: null, compliance: 'unavailable',
    },
    methodology: {
      method: 'مقایسهٔ نرخ ثبت کامل در دو بازه',
      evidence: 'گزارش پوشش ثبت درخواست‌ها و گزارش وقفهٔ ثبت',
      coverage: 'دادهٔ ۳ روز از ۵ روز پس از اجرا ثبت نشده است.',
      limitations: 'مقدار قابل اتکا برای دورهٔ پس از اجرا در دسترس نیست.',
      isolation: 'دادهٔ کافی برای بررسی وجود ندارد.',
    },
    history: [
      { date: '2026-12-03', outcome: 'insufficient_data', observed: null, explanation: 'در بازبینی پوشش، دادهٔ سه روز در دسترس نبود.' },
    ],
  },
  {
    id: 'AR-D-H07',
    title: 'تغییر زمان‌بندی پیام‌های یادآور سبد خرید',
    scope: 'تیم بازاریابی دیجیتال',
    outcome: 'not_isolatable',
    execution: 'Executed',
    measurement: {
      start: '2026-12-01', period: '۵ روز پس از اجرا', latest: '2026-12-06',
      baselineWindow: { from: '2026-11-26', to: '2026-11-30' },
      postWindow: { from: '2026-12-01', to: '2026-12-05' },
    },
    kpi: {
      name: 'نرخ تکمیل خرید', unit: 'درصد', direction: 'higher',
      baseline: 16, observed: 20, target: { operator: 'atLeast', threshold: 19 },
      change: { value: 4, unit: 'واحد درصد' }, achievement: 'met',
    },
    guardrail: {
      name: 'نرخ انصراف از دریافت پیام', unit: 'درصد',
      condition: { operator: 'atMost', threshold: 3 }, observed: 1.8, compliance: 'met',
    },
    methodology: {
      method: 'مقایسهٔ نرخ تکمیل خرید در دو بازه و بررسی رویدادهای هم‌زمان',
      evidence: 'گزارش تکمیل خرید و تقویم تخفیف‌های فروشگاه',
      coverage: 'هر دو بازه کامل‌اند.',
      limitations: 'یک طرح تخفیف نیز هم‌زمان با تغییر پیام‌ها آغاز شد.',
      isolation: 'داده‌ها اثر تغییر زمان پیام را از اثر تخفیف جدا نمی‌کنند.',
    },
    history: [
      { date: '2026-12-06', outcome: 'not_isolatable', observed: 20, explanation: 'نرخ تکمیل خرید افزایش یافت. سهم هر یک از دو تغییر مشخص نیست.' },
    ],
  },
]
