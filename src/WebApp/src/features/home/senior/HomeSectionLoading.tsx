import { Skeleton } from 'antd'

const compactParagraph = { paragraph: { marginBlock: 0 } }
const healthLevels = [1, 3, 6]

export function HomeHealthLoading() {
  return (
    <div role="status">
      <span className="didrah-home__visually-hidden">در حال بارگیری اطلاعات</span>
      <div className="didrah-home__health-loading" aria-hidden="true">
        {healthLevels.map(count => (
          <div className="didrah-home__health-loading-level" key={count}>
            {Array.from({ length: count }, (_, index) => (
              <div className="didrah-home__health-loading-node" key={index}>
                <Skeleton.Avatar style={{ width: 'var(--home-health-placeholder-size)', height: 'var(--home-health-placeholder-size)' }} />
                <Skeleton title={false} paragraph={{ rows: 1, width: '100%' }} styles={compactParagraph} />
              </div>
            ))}
          </div>
        ))}
      </div>
    </div>
  )
}

export function HomeListLoading({ summaryCount }: { summaryCount: number }) {
  return (
    <div role="status">
      <span className="didrah-home__visually-hidden">در حال بارگیری اطلاعات</span>
      <div className="didrah-home__list-loading" aria-hidden="true">
        <div className="didrah-home__loading-summary">
          {Array.from({ length: summaryCount }, (_, index) => (
            <div className="didrah-home__loading-card" key={index}>
              <Skeleton title={false} paragraph={{ rows: 2, width: ['65%', '30%'] }} styles={compactParagraph} />
            </div>
          ))}
        </div>
        <div><Skeleton.Button size="small" style={{ width: 'min(18rem, 100%)' }} /></div>
        <div className="didrah-home__loading-card">
          <Skeleton title={false} paragraph={{ rows: 2, width: ['48%', '70%'] }} styles={compactParagraph} />
        </div>
      </div>
    </div>
  )
}
