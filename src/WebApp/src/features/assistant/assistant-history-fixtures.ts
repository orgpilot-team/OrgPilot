import type { NavigationHistoryGroup } from '../../shared/design-system/patterns/NavigationHistorySidebar'

export const assistantHistoryGroups = [
  {
    id: 'today',
    label: 'امروز',
    items: [
      { id: 'sales-performance', title: 'تحلیل عملکرد فروش' },
      { id: 'overdue-orders', title: 'بررسی سفارش‌های معوق' },
      { id: 'inventory-status', title: 'وضعیت موجودی کالا' },
      { id: 'daily-sales-target', title: 'بررسی تحقق هدف فروش امروز' },
    ],
  },
  {
    id: 'yesterday',
    label: 'دیروز',
    items: [
      { id: 'branch-performance', title: 'مقایسه عملکرد شعب' },
      { id: 'customer-satisfaction', title: 'بررسی رضایت مشتریان' },
      { id: 'branch-stock-shortages', title: 'بررسی کمبود موجودی کالاهای پرفروش در شعب شمال و غرب' },
      { id: 'delivery-delays', title: 'دلایل تأخیر در تحویل سفارش‌ها' },
    ],
  },
  {
    id: 'last-seven-days',
    label: '۷ روز گذشته',
    items: [
      { id: 'weekly-sales', title: 'تحلیل فروش هفتگی' },
      { id: 'unit-performance', title: 'بررسی عملکرد واحدها' },
      { id: 'customer-returns', title: 'بررسی مرجوعی کالا به تفکیک شعبه' },
      { id: 'supplier-deliveries', title: 'وضعیت تحویل کالا از تأمین‌کنندگان' },
    ],
  },
  {
    id: 'older',
    label: 'قدیمی‌تر',
    items: [
      { id: 'management-actions', title: 'پیگیری اقدامات مدیریتی' },
      { id: 'monthly-revenue', title: 'مقایسه درآمد شعب با هدف ماهانه' },
      { id: 'slow-moving-stock', title: 'شناسایی کالاهای کم‌فروش انبار' },
      { id: 'promotion-results', title: 'بررسی اثر تخفیف‌ها بر فروش و حاشیه سود' },
    ],
  },
] as const satisfies readonly NavigationHistoryGroup[]
