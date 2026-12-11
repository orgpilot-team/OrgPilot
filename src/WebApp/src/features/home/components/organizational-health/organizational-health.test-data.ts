import type { OrganizationalHealthNodeData } from './OrganizationalHealthNode'

export const organizationalHealthTestData: readonly OrganizationalHealthNodeData[] = [
  {
    id: 'ORG',
    name: 'آرکا (کل سازمان)',
    score: 85,
    warningCount: 4,
    criticalCount: 3,
    children: [
      {
        id: 'U_SAL',
        name: 'واحد فروش',
        score: 78,
        warningCount: 2,
        criticalCount: 1,
        children: [
          { id: 'T_ENT', name: 'تیم فروش سازمانی', score: 91, warningCount: 0, criticalCount: 0 },
          { id: 'T_DIG', name: 'تیم بازاریابی دیجیتال', score: 64, warningCount: 2, criticalCount: 1 },
        ],
      },
      {
        id: 'U_OPS',
        name: 'واحد عملیات',
        score: 42,
        warningCount: 1,
        criticalCount: 2,
        children: [
          { id: 'T_WH', name: 'تیم انبار', score: 33, warningCount: 1, criticalCount: 2 },
          { id: 'T_SHP', name: 'تیم ارسال', score: 93, warningCount: 0, criticalCount: 0 },
        ],
      },
      {
        id: 'U_SUP',
        name: 'واحد پشتیبانی مشتری',
        score: 88,
        warningCount: 1,
        criticalCount: 0,
        children: [
          { id: 'T_RSP', name: 'تیم پاسخ‌گویی', score: 95, warningCount: 0, criticalCount: 0 },
          { id: 'T_CMP', name: 'تیم شکایات و مرجوعی', score: 72, warningCount: 1, criticalCount: 0 },
        ],
      },
    ],
  },
]
