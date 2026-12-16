import type { Ref } from 'react'

type HybridEntryProps = Readonly<{
  headingRef: Ref<HTMLHeadingElement>
}>

export function HybridEntry({ headingRef }: HybridEntryProps) {
  return (
    <div className="didrah-assistant-entry">
      <header>
        <h2 ref={headingRef} tabIndex={-1}>دستیار هوشمند دیدراه</h2>
        <p>دربارهٔ عملکرد، سفارش‌ها یا کارهای نیازمند پیگیری بپرسید.</p>
      </header>
    </div>
  )
}
