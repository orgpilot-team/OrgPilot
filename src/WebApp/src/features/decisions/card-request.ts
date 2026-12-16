// Route requests to preview only. Confirmation is a separate action on the card.
export function requestsDecisionCard(input: string): boolean {
  const text = input.normalize('NFKC').replace(/[يى]/g, 'ی').replace(/ك/g, 'ک')
    .replace(/[أإ]/g, 'ا').replace(/[\u064b-\u065fـ]/g, '')
    .replace(/[^\p{L}\p{N}]+/gu, ' ').trim()
  const words = new Set(text.split(' '))
  const has = (...terms: string[]) => terms.some(term => words.has(term))
  if (has('نکن', 'نکنید', 'نکنین', 'نساز', 'نده', 'نمیخوام', 'نمیخواهم', 'نمی', 'لغو', 'چرا', 'چگونه', 'چطور')) return false
  const decision = has('تصمیم', 'تصمیمی', 'تصمیمش', 'تصمیمو')
  const reference = decision || has('پیشنهاد', 'پیشنهادت', 'پیشنهادو', 'اقدام', 'راهکار', 'اینو')
  const card = has('کارت', 'کارتش', 'کارتو', 'کارتی')
  const register = has('ثبت', 'ثبتش', 'ذخیره') && has('کن', 'کنید', 'کنین', 'کنی', 'بکن', 'بکنید', 'بشه', 'شود')
  const prepare = has('بساز', 'بسازید', 'بده', 'بدید', 'بدهید', 'بیار', 'بفرست', 'میخوام', 'میخواهم', 'خواهم', 'خوام') ||
    (has('آماده', 'تهیه', 'ایجاد', 'تبدیل', 'نمایش', 'ارائه', 'نشون') && has('کن', 'کنید', 'کنین', 'کنی', 'بکن', 'بشه', 'شود'))
  return (reference && register) || (prepare && (card || (reference && has('تایید'))))
}
