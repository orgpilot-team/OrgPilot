import type { Stage } from './weekly'

// Suggest a stage only. The manager must confirm the report.
export function suggestStage(message = ''): Stage | undefined {
  const text = message.replace(/[‌\s]+/g, ' ').replaceAll('ي', 'ی').replaceAll('ك', 'ک')
  if (/نشد|نکرد|نداد|نشده|نیست|هنوز|خواه|قرار است|[؟?]|اگر|نمی|ناقص|نرسید|بعداً|فردا|قصد دار|باید|ندار|نتوانست|نتونست|لغو|متوقف/.test(text)) return
  if (/اجرا (شد|کرد|شده)|عملی (شد|کرد)|به اجرا (گذاشت|درآورد)|پیاده سازی کرد/.test(text)) return 'executed'
  if (/تکمیل شد|تمام شد|انجام داد|بررسی کرد|به پایان رسید|بررسی به اتمام/.test(text)) return 'reviewed'
  if (/شروع کرد|آغاز کرد|در حال|مشغول/.test(text)) return 'reviewing'
}
