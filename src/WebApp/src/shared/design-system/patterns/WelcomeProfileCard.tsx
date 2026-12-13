import { UserOutlined } from '@ant-design/icons'
import { useId, useState } from 'react'
import { useDidrahTheme } from '../theme/DidrahThemeProvider'
import { Panel } from './Panel'
import { themeSwitchOptions } from '../theme/theme-switch-options'
import '../theme/theme-switch.css'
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
  const { theme, setTheme } = useDidrahTheme()
  const name = managerName.trim()
  const src = avatarSrc?.trim() || undefined

  return (
    <section className="didrah-welcome-profile" lang="fa" dir="rtl" aria-labelledby={headingId}>
      <Panel>
        <div className="didrah-welcome-top">
          <ProfileAvatar key={src} src={src} />
          <div className="didrah-welcome-theme didrah-theme-switch" role="group" aria-label="پوستهٔ رنگی">
            {themeSwitchOptions.map(({ value, label, shapes }) => (
              <button key={value} type="button" aria-label={label.fa} aria-pressed={theme === value} onClick={() => setTheme(value)}>
                <svg viewBox="0 0 36 36" fill="none" aria-hidden="true">
                  {shapes.map((shape, index) => shape.kind === 'path'
                    ? <path key={index} d={shape.d} stroke="currentColor" strokeWidth={shape.strokeWidth}
                        strokeLinejoin={'strokeLinejoin' in shape ? shape.strokeLinejoin : undefined}
                        strokeLinecap={'strokeLinecap' in shape ? shape.strokeLinecap : undefined} />
                    : <circle key={index} cx={shape.cx} cy={shape.cy} r={shape.r} stroke="currentColor" strokeWidth={shape.strokeWidth} />)}
                </svg>
              </button>
            ))}
          </div>
        </div>
        <time className="didrah-welcome-date" dateTime={date.toISOString()}>{persianDate.format(date)}</time>
        <h2 className="didrah-welcome-heading" id={headingId}>
          خوش آمدید{name && <>،<br />{' '}<bdi>{name}</bdi></>}
        </h2>
      </Panel>
    </section>
  )
}
