import { registerHooks } from 'node:module'
import { cp, mkdir, readFile, writeFile } from 'node:fs/promises'
import { resolve, join } from 'node:path'

const design = new URL('../../src/WebApp/src/shared/design-system/', import.meta.url)
const publicAssets = new URL('../../src/WebApp/public/', import.meta.url)
const output = resolve(process.argv[2] ?? 'deploy/keycloak/themes/didrah/login')
const css = join(output, 'resources', 'css')

// Node's TypeScript stripping can load the design tokens; resolve their existing
// extensionless relative imports without changing the WebApp's compiler settings.
registerHooks({
  resolve(specifier, context, nextResolve) {
    if (context.parentURL?.startsWith(design.href) && specifier.startsWith('.') && !specifier.endsWith('.ts')) {
      return nextResolve(new URL(specifier + '.ts', context.parentURL).href, context)
    }
    return nextResolve(specifier, context)
  },
})

const { darkTheme } = await import(new URL('tokens/dark-theme.ts', design))
const { lightTheme } = await import(new URL('tokens/light-theme.ts', design))
const { layout } = await import(new URL('tokens/layout.ts', design))
const { themeSwitchOptions } = await import(new URL('theme/theme-switch-options.ts', design))
const { applyLayout, applyThemeVariables, applyTypography } = await import(new URL('theme/css-variables.ts', design))

function variables(theme, colors) {
  const values = new Map()
  const style = {
    setProperty: (name, value) => values.set(name, value),
    removeProperty: name => values.delete(name),
  }
  applyThemeVariables(style, theme, colors)
  applyLayout(style)
  applyTypography(style)
  style.setProperty('--didrah-control-height', layout.controlHeight + 'px')
  return [...values].map(([name, value]) => '  ' + name + ': ' + value + ';').join('\n')
}

const controls = await readFile(new URL('theme/ant-controls.css', design), 'utf8')
const rootControls = controls.match(/:root(?:\[data-theme="light"\])?\s*\{[^}]*\}/g)
if (rootControls?.length !== 2 || !rootControls[0].includes('--didrah-control-fill') ||
    !rootControls[1].includes('--didrah-control-fill')) {
  throw new Error('Soft Glass root variable contract changed; review the Keycloak adapter.')
}

await mkdir(css, { recursive: true })
await writeFile(join(css, 'tokens.css'), [
  '/* Generated from the DIDRAH WebApp design system. Do not edit. */',
  ':root {\n' + variables('dark', darkTheme) + '\n}',
  ':root[data-theme="light"] {\n' + variables('light', lightTheme) + '\n}',
  ...rootControls,
].join('\n\n') + '\n')
await cp(new URL('fonts/dastkhat/', publicAssets), join(output, 'resources', 'fonts', 'dastkhat'), { recursive: true })
await cp(new URL('licenses/dastkhat/', publicAssets), join(output, 'resources', 'licenses', 'dastkhat'), { recursive: true })

const themeScript = await readFile(new URL('./didrah-theme.js', import.meta.url), 'utf8')
const optionsMarker = '/* BUILD_THEME_SWITCH_OPTIONS */ []'
if (themeScript.split(optionsMarker).length !== 2) {
  throw new Error('Expected one theme selector options marker in the Keycloak script.')
}
const js = join(output, 'resources', 'js')
await mkdir(js, { recursive: true })
await writeFile(join(js, 'didrah-theme.js'), themeScript.replace(optionsMarker, JSON.stringify(themeSwitchOptions)))
await cp(new URL('theme/theme-switch.css', design), join(css, 'theme-switch.css'))
