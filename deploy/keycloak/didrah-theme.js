(() => {
  const root = document.documentElement
  const storageKey = 'didrah-theme'
  const options = /* BUILD_THEME_SWITCH_OPTIONS */ []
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
    group.setAttribute('aria-label', fa ? 'پوستهٔ رنگی' : 'Appearance')
    const svgNamespace = 'http://www.w3.org/2000/svg'
    const buttons = options.map(({ value, label, shapes }) => {
      const button = document.createElement('button')
      button.type = 'button'
      button.setAttribute('aria-label', label[fa ? 'fa' : 'en'])
      const svg = document.createElementNS(svgNamespace, 'svg')
      svg.setAttribute('viewBox', '0 0 36 36')
      svg.setAttribute('fill', 'none')
      svg.setAttribute('aria-hidden', 'true')
      for (const { kind, ...attributes } of shapes) {
        const shape = document.createElementNS(svgNamespace, kind)
        shape.setAttribute('stroke', 'currentColor')
        for (const [name, attribute] of Object.entries(attributes)) {
          shape.setAttribute(name.replace(/[A-Z]/g, letter => '-' + letter.toLowerCase()), String(attribute))
        }
        svg.append(shape)
      }
      button.append(svg)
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
