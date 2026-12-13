import type { OrganizationalHealthNodeData } from './OrganizationalHealthNode'

export const organizationalHealthTestData: readonly OrganizationalHealthNodeData[] = [
  {
    id: 'ORG',
    name: 'آرکا',
    score: 85,
    classification: 'healthy',
    warningCount: 4,
    criticalCount: 3,
    children: [
      {
        id: 'U_SAL',
        name: 'فروش',
        score: 78,
        classification: 'warning',
        warningCount: 2,
        criticalCount: 1,
        children: [
          { id: 'T_ENT', name: 'فروش سازمانی', score: 91, classification: 'healthy', warningCount: 0, criticalCount: 0 },
          { id: 'T_DIG', name: 'بازاریابی دیجیتال', score: 64, classification: 'warning', warningCount: 2, criticalCount: 1 },
        ],
      },
      {
        id: 'U_OPS',
        name: 'عملیات',
        score: 42,
        classification: 'critical',
        warningCount: 1,
        criticalCount: 2,
        children: [
          { id: 'T_WH', name: 'انبار', score: 33, classification: 'critical', warningCount: 1, criticalCount: 2 },
          { id: 'T_SHP', name: 'ارسال', score: 93, classification: 'healthy', warningCount: 0, criticalCount: 0 },
        ],
      },
      {
        id: 'U_SUP',
        name: 'پشتیبانی مشتری',
        score: 88,
        classification: 'healthy',
        warningCount: 1,
        criticalCount: 0,
        children: [
          { id: 'T_RSP', name: 'پاسخ‌گویی', score: 95, classification: 'healthy', warningCount: 0, criticalCount: 0 },
          { id: 'T_CMP', name: 'شکایات و مرجوعی', score: 72, classification: 'warning', warningCount: 1, criticalCount: 0 },
        ],
      },
    ],
  },
]
