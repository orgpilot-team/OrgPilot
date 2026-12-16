import { Button } from 'antd'
import { useNavigate } from 'react-router'
import { DecisionCard } from '../../shared/design-system/patterns/DecisionCard'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { exactPersian } from '../../shared/visualization/charts/ProductCharts'
import type { Decision } from './weekly'

export const humanControl = 'با تأیید نهایی، بررسی صف پاسخ اول و ظرفیت شیفت‌ها تا مهلت درج‌شده به مدیر پشتیبانی واگذار می‌شود. هیچ نیرویی به‌صورت خودکار توسط سیستم جابه‌جا نمی‌شود.'

export function weeklyCard({ entry, metric, action, criterion, risk }: Decision) {
  const misses = metric.days.filter(d => !d.met).length.toLocaleString('fa-IR')
  const target = exactPersian(metric.target)
  return {
    title: 'کاهش زمان پاسخ اول', scope: 'سازمان · پشتیبانی',
    recommendedAction: action,
    summary: metric.label + ' در ' + misses + ' روز از ۷ روز از هدف ' + target + ' ساعت بیشتر بود.',
    owner: entry.assignmentId ? 'مدیر پشتیبانی · واگذارشده' : 'مدیر پشتیبانی · پیشنهادی',
    deadline: fullDate(entry.proposedDue) + (entry.assignmentId ? '' : ' · پیشنهادی'),
    estimatedImpact: 'برآورد عددی در دسترس نیست', estimatedCost: 'نامشخص',
    confidence: 'علت تأخیر قطعی نیست', risk, successCriteria: [criterion],
    evidence: metric.days.map(d => fullDate(d.date) + ' · ' + exactPersian(d.value) + ' ساعت · ' +
      (d.met ? 'در محدودهٔ هدف' : 'خارج از هدف')),
    alternatives: ['فعلاً ظرفیت شیفت‌ها و زمان ورود تیکت‌ها را بررسی کنید و تخصیص نیرو را به بعد از بررسی موکول کنید.'],
  }
}

export function WeeklyDecision({ item, close }: { item: Decision; close: () => void }) {
  const navigate = useNavigate()
  return <div className="didrah-weekly-decision">
    <DecisionCard status={item.entry.confirmedAt ? 'confirmed' : 'registered'} density="compact" decision={weeklyCard(item)} />
    <Button type="primary" onClick={() => {
      close()
      navigate('/?decision=' + encodeURIComponent(item.entry.jobId))
    }}>مشاهده در کارتابل تصمیم‌ها</Button>
  </div>
}
