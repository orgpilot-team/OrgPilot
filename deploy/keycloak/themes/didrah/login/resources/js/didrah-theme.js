(() => {
  const root = document.documentElement
  const storageKey = 'didrah-theme'
  let theme = 'dark'
  try {
    if (window.localStorage.getItem(storageKey) === 'light') theme = 'light'
  } catch {
    // Theme remains usable with blocked storage.
  }

  function apply(value) {
    theme = value
    root.dataset.theme = value
    root.style.colorScheme = value
    root.classList.toggle('pf-v5-theme-dark', value === 'dark')
    try { window.localStorage.setItem(storageKey, value) } catch { /* preference only */ }
  }

  apply(theme)
  if (root.lang.startsWith('fa')) root.dir = 'rtl'

  function mount() {
    const header = document.getElementById('kc-header')
    if (!header) return
    const fa = root.lang.startsWith('fa')
    const group = document.createElement('div')
    group.className = 'didrah-theme-switch'
    group.setAttribute('role', 'group')
    group.setAttribute('aria-label', fa ? 'حالت نمایش' : 'Appearance')
    const buttons = ['dark', 'light'].map(value => {
      const button = document.createElement('button')
      button.type = 'button'
      button.textContent = value === 'dark' ? (fa ? 'تاریک' : 'Dark') : (fa ? 'روشن' : 'Light')
      button.setAttribute('aria-pressed', String(theme === value))
      button.addEventListener('click', () => {
        apply(value)
        for (const item of buttons) item.button.setAttribute('aria-pressed', String(theme === item.value))
      })
      group.append(button)
      return { button, value }
    })
    header.append(group)
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', mount, { once: true })
  else mount()
})()
