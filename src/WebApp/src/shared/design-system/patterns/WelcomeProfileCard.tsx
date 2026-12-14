import { UserOutlined } from '@ant-design/icons'
import { useId, useState } from 'react'
import { ThemeSwitch } from '../theme/ThemeSwitch'
import { Panel } from './Panel'
import './welcome-profile-card.css'

export type WelcomeProfileCardProps = {
  managerName?: string
  avatarSrc?: string
  /** A valid Date. The card uses the local day in Tehran. */
  date: Date
}

const persianDate = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian',
  numberingSystem: 'arabext',
  timeZone: 'Asia/Tehran',
  weekday: 'long',
  day: 'numeric',
  month: 'long',
})

function ProfileAvatar({ src }: { src?: string }) {
  const [loaded, setLoaded] = useState(false)

  return (
    <span className="didrah-welcome-avatar" aria-hidden="true">
      {!loaded && <UserOutlined />}
      {src && (
        <img
          alt=""
          src={src}
          data-loaded={loaded}
          onLoad={() => setLoaded(true)}
          onError={() => setLoaded(false)}
        />
      )}
    </span>
  )
}

export function WelcomeProfileCard({ managerName = '', avatarSrc, date }: WelcomeProfileCardProps) {
  const headingId = useId()
  const name = managerName.trim()
  const src = avatarSrc?.trim() || undefined

  return (
    <section className="didrah-welcome-profile" lang="fa" dir="rtl" aria-labelledby={headingId}>
      <Panel>
        <div className="didrah-welcome-top">
          <ProfileAvatar key={src} src={src} />
          <ThemeSwitch className="didrah-welcome-theme" />
        </div>
        <time className="didrah-welcome-date" dateTime={date.toISOString()}>{persianDate.format(date)}</time>
        <h2 className="didrah-welcome-heading" id={headingId}>
          خوش آمدید{name && <>،<br />{' '}<bdi>{name}</bdi></>}
        </h2>
      </Panel>
    </section>
  )
}
