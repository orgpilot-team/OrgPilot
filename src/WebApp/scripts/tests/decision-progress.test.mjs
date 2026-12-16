import assert from 'node:assert/strict'
import { test } from 'node:test'
import { suggestStage } from '../../src/features/decisions/progress-stage.ts'

test('Support can describe review and execution in Persian', () => {
  assert.equal(suggestStage('در حال بررسی ظرفیت شیفت‌ها هستم.'), 'reviewing')
  assert.equal(suggestStage('بررسی ساعت‌های پرتراکم و ظرفیت شیفت‌ها را انجام دادم. بررسی اولیه تکمیل شده است.'), 'reviewed')
  assert.equal(suggestStage('اقدام مورد تأیید را اجرا کردیم و از امروز وضعیت زمان پاسخ اول را پایش می‌کنیم.'), 'executed')
  assert.equal(suggestStage('طرح را پياده‌سازي كرديم.'), 'executed')
})

test('Ambiguous, negative or planned work requires a manual choice', () => {
  for (const text of ['', 'بررسی شد اما هنوز اجرا نشده است.', 'اجرا کردیم؟', 'فردا اجرا خواهد شد.',
    'اگر اجرا شد اطلاع دهید.', 'شیفت‌ها را دیدم.', 'اقدام اجرا نشد.', 'طرح را اجرا نکردیم.']) {
    assert.equal(suggestStage(text), undefined, text)
  }
})
