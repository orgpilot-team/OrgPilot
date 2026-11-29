import type { assistantHistoryGroups } from './assistant-history-fixtures'
import type { ConversationMessage, MessageBlock } from './ConversationTranscript'
import type { AnalyticalAnswer } from './AnalyticalResponse'
import { branchSalesAnalysis, deliverySurveyAnalysis, overdueOrderAnalysis, weeklySalesAnalysis } from './assistant-analysis-fixtures'

type ConversationId = typeof assistantHistoryGroups[number]['items'][number]['id']

function preview(question: string, answer: string | readonly MessageBlock[], analysis?: AnalyticalAnswer): readonly ConversationMessage[] {
  return [
    { id: 'question', author: 'manager', time: '08:34', blocks: [{ kind: 'paragraph', text: question }] },
    { id: 'answer', author: 'assistant', time: '08:35', analysis, blocks: typeof answer === 'string' ? [{ kind: 'paragraph', text: answer }] : answer },
  ]
}

export const assistantConversationPreviews: Readonly<Partial<Record<string, readonly ConversationMessage[]>>> = {
  'sales-performance': [
    ...preview('فروش دیروز چقدر به هدف رسید؟\nمی‌خواهم بدانم کدام کانال بیشترین فاصله را داشت.', [
      { kind: 'heading', text: 'فروش دیروز در برابر هدف' },
      { kind: 'paragraph', text: ['آرکا ', { strong: '۹۲٪ هدف فروش روزانه' }, ' را محقق کرد. بیشترین فاصله در کانال آنلاین بود.'] },
      { kind: 'list', items: [
        ['فروش حضوری به ', { strong: '۹۷٪ هدف' }, ' رسید.'],
        ['فروش آنلاین به ', { strong: '۸۴٪ هدف' }, ' رسید.'],
        'فروش سازمانی مطابق هدف روزانه بود.',
      ] },
    ]),
    { id: 'online', author: 'manager', time: '08:37', blocks: [{ kind: 'paragraph', text: 'برای فروش آنلاین از کجا شروع کنیم؟' }] },
    { id: 'online-review', author: 'assistant', time: '08:38', blocks: [
      { kind: 'heading', text: 'اول وضعیت کالاهای کمپین را بررسی کنید' },
      { kind: 'paragraph', text: 'چند کالای پرفروش در بخشی از روز ناموجود بودند. هم‌زمان نرخ تکمیل خرید کاهش یافت. این هم‌زمانی برای اثبات علت کافی نیست.' },
      { kind: 'list', items: [
        'زمان ناموجود شدن کالاها را با زمان افت تکمیل خرید مقایسه کنید.',
        'از تیم فروش آنلاین بخواهید موارد لغو ناشی از نبود موجودی را بررسی کند.',
      ] },
    ] },
    { id: 'follow-up', author: 'manager', time: '08:40', blocks: [{ kind: 'paragraph', text: 'در جلسهٔ ظهر چه چیزی را پیگیری کنیم؟' }] },
    { id: 'follow-up-review', author: 'assistant', time: '08:41', blocks: [
      { kind: 'paragraph', text: ['از فروش و انبار بخواهید ', { strong: 'زمان تأمین دوبارهٔ کالاهای کمپین' }, ' را مشخص کنند. سپس بررسی کنید آیا با بازگشت موجودی، نرخ تکمیل خرید بهتر می‌شود.'] },
    ] },
  ],
  'overdue-orders': preview('کدام سفارش‌های معوق را اول بررسی کنیم؟', [
    { kind: 'heading', text: 'اولویت با سفارش‌های آماده‌نشده است' },
    { kind: 'paragraph', text: 'بیشترین تعداد سفارش‌های معوق و طولانی‌ترین تأخیر در مرحلهٔ جمع‌آوری انبار ثبت شده است.' },
  ], overdueOrderAnalysis),
  'inventory-status': preview('برای کالاهای پرفروش کسری موجودی داریم؟', 'دو قلم از کالاهای کمپین آنلاین در انبار مرکزی به نقطهٔ سفارش رسیده‌اند. پیش از ثبت سفارش خرید، موجودی قابل انتقال را بررسی کنید.'),
  'daily-sales-target': preview('برای رسیدن به هدف فروش امروز چه چیزی را بررسی کنم؟', 'ابتدا فروش آنلاین را مرور کنید. این کانال دیروز بیشترین فاصله را از هدف داشت و موجودی کالاهای کمپین باید پیش از ادامهٔ تبلیغات بررسی شود.'),
  'branch-performance': preview('فروش شعب در مقایسه با هدف هفتگی چگونه بود؟', 'فروش شعبهٔ شمال از هدف هفتگی گذشت. شعبهٔ غرب پایین‌تر از هدف ماند و دادهٔ شعبهٔ مرکز هنوز ثبت نشده است.', branchSalesAnalysis),
  'customer-satisfaction': preview('آیا رضایت مشتریان از تحویل سفارش در آخرین روز گزارش کاهش یافته است؟', 'ارزیابی تغییر رضایت مشتری برای این روز هنوز ممکن نیست.', deliverySurveyAnalysis),
  'branch-stock-shortages': preview('کسری موجودی کالاهای پرفروش در کدام شعب مهم‌تر است؟', 'شعبهٔ غرب دو قلم پرفروش را کمتر از حد سفارش دارد. موجودی شعبهٔ شمال برای انتقال یک قلم کافی است.'),
  'delivery-delays': preview('تأخیر تحویل از چه مرحله‌ای شروع شد؟', 'بیشترین توقف پیش از تحویل سفارش به تیم ارسال ثبت شد. اول زمان جمع‌آوری در انبار را بررسی کنید.'),
  'weekly-sales': preview('فروش این هفته نسبت به هفتهٔ قبل چطور بود؟', 'فروش خالص هفتگی افزایش یافت. فروش در هر روز هفته از روز متناظر در هفتهٔ قبل بیشتر بود.', weeklySalesAnalysis),
  'unit-performance': preview('کدام واحدها به پیگیری نیاز داشتند؟', 'عملیات و پشتیبانی مشتری نیاز به پیگیری داشتند. اولی به دلیل طولانی شدن جمع‌آوری و دومی به دلیل افزایش صف پاسخ‌گویی.'),
  'customer-returns': preview('در گزارش مرجوعی شعب چه نکته‌ای مهم بود؟', 'سهم مرجوعی ناشی از مغایرت کالا در شعبهٔ غرب بالاتر بود. تعداد مرجوعی در شعبهٔ شمال برای نتیجه‌گیری دربارهٔ روند کافی نبود.'),
  'supplier-deliveries': preview('کدام تحویل تأمین‌کننده نیاز به پیگیری داشت؟', 'تحویل اقلام بسته‌بندی به انبار مرکزی عقب افتاده بود. زمان تحویل تازه را از واحد خرید پیگیری کنید.'),
  'management-actions': preview('کدام اقدام مدیریتی هنوز باز است؟', 'بررسی اثر اولویت‌بندی سفارش‌های قدیمی باز است. سرپرست انبار باید زمان جمع‌آوری و نرخ خطای بسته‌بندی را مرور کند.'),
  'monthly-revenue': preview('کدام شعبه بیشترین فاصله را از هدف درآمد ماهانه داشت؟', 'شعبهٔ غرب بیشترین فاصله را داشت. پیش از تغییر هدف، سهم گروه‌های کالا در این فاصله را بررسی کنید.'),
  'slow-moving-stock': preview('با کالاهای کم‌گردش انبار چه کنیم؟', 'دو گروه کالا بیش از یک دورهٔ تأمین در انبار مانده‌اند. پیش از سفارش دوباره، امکان انتقال به شعب با تقاضای بیشتر را بررسی کنید.'),
  'promotion-results': preview('تخفیف‌ها بر حاشیهٔ سود چه اثری داشتند؟', 'تعداد سفارش‌های کمپین رشد کرد و حاشیهٔ سود هر سفارش کمتر شد. نتیجه را پس از ثبت مرجوعی‌های کمپین دوباره بررسی کنید.'),
} satisfies Record<ConversationId, readonly ConversationMessage[]>
