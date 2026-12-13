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

  function mountLanguageSwitch() {
    const select = document.getElementById('login-select-toggle')
    const control = select?.closest('.pf-v5-c-form-control')
    if (!control || select.options.length !== 2) return

    const targets = new Map(Array.from(select.options, option => {
      const url = new URL(option.value, window.location.href)
      return [url.searchParams.get('kc_locale'), { url, selected: option.selected }]
    }))
    if (!targets.has('en') || !targets.has('fa')) return

    const switcher = document.createElement('nav')
    switcher.className = 'didrah-language-switch'
    switcher.setAttribute('aria-label', select.getAttribute('aria-label'))
    switcher.dir = 'ltr'

    for (const [locale, label, symbol] of [['en', 'English', 'EN'], ['fa', 'فارسی', 'فا']]) {
      const { url, selected } = targets.get(locale)
      const link = document.createElement('a')
      link.href = url.href
      link.lang = locale
      link.dir = 'auto'
      link.setAttribute('aria-label', label)
      if (selected) link.setAttribute('aria-current', 'true')

      const mark = document.createElement('span')
      mark.className = 'didrah-language-switch__mark'
      mark.setAttribute('aria-hidden', 'true')
      mark.textContent = symbol
      link.append(mark)
      switcher.append(link)
    }

    control.replaceWith(switcher)
  }

  function mountThemeSwitch() {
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

  function mount() {
    mountThemeSwitch()
    mountLanguageSwitch()
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', mount, { once: true })
  else mount()
})()
