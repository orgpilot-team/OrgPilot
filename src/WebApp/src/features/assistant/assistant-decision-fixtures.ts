import type { DecisionCardData } from '../../shared/design-system/patterns/DecisionCard'
import type { DecisionComposerItem } from '../../shared/design-system/patterns/DecisionComposer'
import type { assistantHistoryGroups } from './assistant-history-fixtures'

type ConversationId = typeof assistantHistoryGroups[number]['items'][number]['id']
type DecisionExample = {
  messageId: string
  original: DecisionComposerItem
  revised?: DecisionComposerItem
}

const overdueOrderDecision = {
  title: 'اولویت‌بندی جمع‌آوری سفارش‌های معوق',
  version: '۱',
  scope: 'آرکا · انبار مرکزی · سفارش‌های آنلاین',
  recommendedAction: 'دو نفر را برای دو ساعت به جمع‌آوری سفارش‌های دارای موعد تحویل امروز اختصاص دهید.',
  summary: 'از ۲۴ سفارش معوق، ۱۷ سفارش در مرحلهٔ جمع‌آوری مانده‌اند. ابتدا سفارش‌های دارای موعد امروز را از صف عمومی جدا کنید.',
  estimatedImpact: 'جمع‌آوری ۱۲ سفارش در دو ساعت، با فرض ۳ سفارش در هر نفرساعت',
  confidence: 'متوسط',
  risk: 'کاهش ظرفیت جمع‌آوری سفارش‌های جدید در همان بازه',
  owner: 'سرپرست انبار مرکزی',
  deadline: '۵ مهر ۱۴۰۵، پایان شیفت صبح',
  estimatedCost: '۴ نفرساعت از ظرفیت شیفت',
  proposedChanges: [
    'دو نفر از تیم جمع‌آوری برای دو ساعت به صف سفارش‌های معوق منتقل شوند.',
    'در صف معوق، سفارش‌های دارای موعد تحویل امروز در اولویت قرار گیرند.',
  ],
  evidence: ['گزارش سفارش‌های باز تا پایان ۴ مهر: ۱۷ سفارش در جمع‌آوری مانده و بیشترین تأخیر در این مرحله ۱۹ ساعت است.'],
  alternatives: ['یک نفر را برای دو ساعت اختصاص دهید تا ظرفیت بیشتری برای سفارش‌های جدید باقی بماند.'],
  successCriteria: ['دست‌کم ۱۲ سفارش معوق تا پایان بازه جمع‌آوری و به مرحلهٔ بعد تحویل داده شود.'],
} satisfies DecisionCardData

export const assistantDecisionExamples: Readonly<Partial<Record<string, DecisionExample>>> = {
  'overdue-orders': {
    messageId: 'answer',
    original: { id: 'overdue-order-priority', status: 'proposed', data: overdueOrderDecision },
    revised: {
      id: 'overdue-order-priority',
      status: 'proposed',
      data: {
        ...overdueOrderDecision,
        version: '۲',
        recommendedAction: 'یک نفر را برای دو ساعت به جمع‌آوری سفارش‌های دارای موعد تحویل امروز اختصاص دهید.',
        estimatedImpact: 'جمع‌آوری ۶ سفارش در دو ساعت، با فرض ۳ سفارش در هر نفرساعت',
        risk: 'سفارش‌های بیشتری در صف معوق می‌مانند و به شیفت بعد منتقل می‌شوند.',
        estimatedCost: '۲ نفرساعت از ظرفیت شیفت',
        proposedChanges: [
          'یک نفر از تیم جمع‌آوری برای دو ساعت به صف سفارش‌های معوق منتقل شود.',
          'در صف معوق، سفارش‌های دارای موعد تحویل امروز در اولویت قرار گیرند.',
        ],
        alternatives: ['دو نفر را برای دو ساعت اختصاص دهید تا هدف جمع‌آوری به ۱۲ سفارش برسد.'],
        successCriteria: ['دست‌کم ۶ سفارش معوق تا پایان بازه جمع‌آوری و به مرحلهٔ بعد تحویل داده شود.'],
      },
    },
  },
  'branch-performance': {
    messageId: 'answer',
    original: {
      id: 'west-branch-sales-review',
      status: 'proposed',
      data: {
        title: 'بررسی فاصلهٔ فروش شعبهٔ غرب از هدف',
        version: '۱',
        scope: 'آرکا · شعبهٔ غرب',
        recommendedAction: 'موجودی و فروش سه گروه پرفروش شعبهٔ غرب را با گزارش هفتهٔ قبل مقایسه کنید.',
        summary: 'فروش خالص شعبهٔ غرب ۱۰۸ میلیون تومان بود. هدف ۱۲۰ میلیون تومان بود.',
        owner: 'مدیر شعبهٔ غرب',
        deadline: '۱۵ شهریور ۱۴۰۵، پایان شیفت صبح',
        evidence: ['دفتر فروش شعب و برنامهٔ اهداف فروش، ۷ تا ۱۳ شهریور ۱۴۰۵. فروش شعبهٔ مرکز برای این دوره ثبت نشده است.'],
        proposedChanges: ['بررسی سه گروه پرفروش به کارهای شیفت صبح شعبهٔ غرب اضافه شود.'],
        successCriteria: ['فاصله از هدف به تفکیک سه گروه کالا و وضعیت موجودی آن‌ها گزارش شود.'],
      },
    },
  },
} satisfies Partial<Record<ConversationId, DecisionExample>>
