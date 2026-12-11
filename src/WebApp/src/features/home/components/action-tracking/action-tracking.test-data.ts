import type { ActionTrackingEntry } from './ActionItem'

// AR-D-102 is the confirmed decision in the Decision Worklist fixture.
const decision = {
  id: 'AR-D-102',
  title: 'تنظیم پوشش ساعات پرترافیک پشتیبانی',
  proposer: 'سارا زمانی',
  approver: 'مدیر ارشد آرکا',
}

const shiftPlan = {
  id: 'AR-A-201',
  title: 'بازتنظیم برنامهٔ شیفت پاسخ‌گویی',
  status: 'Executed',
} as const

const startShift = {
  id: 'AR-A-202',
  title: 'استقرار پوشش جدید در ساعات پرترافیک',
  status: 'InProgress',
} as const

export const actionTrackingTestData: readonly ActionTrackingEntry[] = [
  {
    ...startShift,
    description: 'یک کارشناس شیفت کم‌ترافیک را به بازهٔ ۱۱ تا ۱۳ منتقل کنید و پوشش هر دو بازه را بررسی کنید.',
    scope: 'تیم پاسخ‌گویی',
    assignee: 'نیلوفر احمدی، سرپرست تیم پاسخ‌گویی',
    deadline: '2026-12-10T13:00:00+03:30',
    overdue: true,
    waitingForPrerequisite: false,
    decision,
    prerequisite: shiftPlan,
    history: [
      { status: 'Scheduled', actor: 'مدیر ارشد آرکا', timestamp: '2026-12-08T12:00:00+03:30' },
      { status: 'InProgress', actor: 'نیلوفر احمدی', timestamp: '2026-12-10T11:00:00+03:30' },
    ],
  },
  {
    id: 'AR-A-203',
    title: 'پایش زمان اولین پاسخ پس از تغییر شیفت',
    description: 'پس از استقرار پوشش جدید، زمان اولین پاسخ و رضایت مشتری را برای پنج روز کاری ثبت کنید.',
    scope: 'واحد پشتیبانی مشتری',
    assignee: 'سارا زمانی، مدیر پشتیبانی مشتری',
    status: 'Scheduled',
    deadline: '2026-12-20T16:00:00+03:30',
    overdue: false,
    waitingForPrerequisite: true,
    decision,
    prerequisite: startShift,
    history: [{ status: 'Scheduled', actor: 'مدیر ارشد آرکا', timestamp: '2026-12-08T12:00:00+03:30' }],
  },
  {
    ...shiftPlan,
    description: 'تقویم شیفت را برای پوشش بازهٔ ۱۱ تا ۱۳ تنظیم کنید و نسخهٔ نهایی را در دفتر شیفت ثبت کنید.',
    scope: 'تیم پاسخ‌گویی',
    assignee: 'نیلوفر احمدی، سرپرست تیم پاسخ‌گویی',
    deadline: '2026-12-09T16:00:00+03:30',
    overdue: false,
    waitingForPrerequisite: false,
    decision,
    history: [
      { status: 'Scheduled', actor: 'مدیر ارشد آرکا', timestamp: '2026-12-08T12:00:00+03:30' },
      { status: 'InProgress', actor: 'نیلوفر احمدی', timestamp: '2026-12-09T09:15:00+03:30' },
      { status: 'Executed', actor: 'نیلوفر احمدی', timestamp: '2026-12-09T14:45:00+03:30' },
    ],
    executedAt: '2026-12-09T14:30:00+03:30',
    evidenceRef: 'دفتر شیفت تیم پاسخ‌گویی، ثبت ۱۸ آذر ۱۴۰۵',
  },
  {
    id: 'AR-A-204',
    title: 'بررسی پوشش صف شکایات هنگام جابه‌جایی شیفت',
    description: 'پوشش صف شکایات را در بازهٔ کم‌ترافیک بررسی کنید تا زمان انتظار این صف افزایش پیدا نکند.',
    scope: 'تیم شکایات و مرجوعی',
    assignee: 'رضا کریمی، سرپرست تیم شکایات و مرجوعی',
    status: 'InProgress',
    deadline: '2026-12-14T15:00:00+03:30',
    overdue: false,
    waitingForPrerequisite: false,
    decision,
    history: [
      { status: 'Scheduled', actor: 'مدیر ارشد آرکا', timestamp: '2026-12-08T12:00:00+03:30' },
      { status: 'InProgress', actor: 'رضا کریمی', timestamp: '2026-12-10T09:00:00+03:30' },
    ],
  },
]
