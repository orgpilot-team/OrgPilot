import { spawn } from 'node:child_process'
import { readFile, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { resolve } from 'node:path'

const [assembly, mode] = process.argv.slice(2)
if (!assembly || !['--write', '--check'].includes(mode)) {
  throw new Error('Pass the built Backend DLL and --write or --check.')
}

const backend = spawn('dotnet', [resolve(assembly)], {
  env: {
    ...process.env,
    ASPNETCORE_ENVIRONMENT: 'Development',
    DOTNET_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: 'http://127.0.0.1:0',
    'Logging__LogLevel__Microsoft.Hosting.Lifetime': 'Information',
    ConnectionStrings__Product: 'Host=127.0.0.1;Database=contract;Username=contract',
    Archive__RootPath: tmpdir(),
    Observability__ExportEnabled: 'false',
    Replay__ControlKey: '',
    ProductLogin__Enabled: 'true',
    ProductLogin__Issuer: 'https://identity.example.invalid/realms/orgpilot',
    ProductLogin__ClientId: 'contract',
    ProductLogin__ClientSecret: 'unused',
    ProductLogin__ProvisioningClientId: 'contract',
    ProductLogin__ProvisioningClientSecret: 'unused',
  },
  stdio: ['ignore', 'pipe', 'inherit'],
})

function readOrigin() {
  return new Promise((resolveOrigin, reject) => {
    const timer = setTimeout(() => reject(new Error('Backend did not start.')), 30_000)
    let output = ''
    backend.stdout.setEncoding('utf8')
    backend.stdout.on('data', chunk => {
      output += chunk
      const match = output.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)\b/)
      if (match) {
        clearTimeout(timer)
        resolveOrigin(match[1])
      }
    })
    backend.once('exit', code => {
      clearTimeout(timer)
      reject(new Error(`Backend exited with status ${code}.\n${output}`))
    })
    backend.once('error', error => {
      clearTimeout(timer)
      reject(error)
    })
  })
}

function renderType(schema) {
  if (schema.$ref?.startsWith('#/components/schemas/')) return schema.$ref.split('/').at(-1)
  const variants = schema.oneOf ?? schema.anyOf
  if (variants) return variants.map(renderType).join(' | ')
  if (schema.enum) return schema.enum.map(value => JSON.stringify(value)).join(' | ')
  if (Array.isArray(schema.type)) {
    return schema.type.map(type => renderType({ ...schema, type, nullable: false })).join(' | ')
  }
  const nullable = schema.nullable ? ' | null' : ''
  switch (schema.type) {
    case 'object': {
      const properties = Object.entries(schema.properties).map(([name, property]) =>
        `  readonly ${JSON.stringify(name)}${schema.required?.includes(name) ? '' : '?'}: ${renderType(property)}`)
      return `{\n${properties.join('\n')}\n}${nullable}`
    }
    case 'array': return `ReadonlyArray<${renderType(schema.items)}>${nullable}`
    case 'integer':
    case 'number': return `number${nullable}`
    case 'boolean':
    case 'string':
    case 'null': return `${schema.type}${nullable}`
    default: throw new Error(`Unsupported account schema: ${JSON.stringify(schema)}`)
  }
}

async function update(file, content) {
  const path = new URL(`../src/shared/api/${file}`, import.meta.url)
  if (mode === '--write') await writeFile(path, content)
  else if ((await readFile(path, 'utf8')).replaceAll('\r\n', '\n') !== content) {
    throw new Error(`${file} differs from the Backend contract. Regenerate it with --write.`)
  }
}

try {
  const origin = await readOrigin()
  const response = await fetch(`${origin}/openapi/web-v1.json`, { signal: AbortSignal.timeout(10_000) })
  if (!response.ok) throw new Error(`OpenAPI generation returned ${response.status}.`)
  const document = await response.json()
  // ASP.NET reports the temporary listener as a server. The published contract is origin-relative.
  delete document.servers
  const operation = document.paths?.['/api/account/session']?.get
  if (operation?.operationId !== 'GetAccountSession') throw new Error('Account session operation is missing.')
  const schemas = Object.entries(document.components.schemas).sort(([left], [right]) => left.localeCompare(right))
  const types = schemas.map(([name, schema]) => `export type ${name} = ${renderType(schema)}`)
  await update('web-v1.openapi.json', JSON.stringify(document, null, 2) + '\n')
  await update('account-contract.ts', '// Generated from web-v1.openapi.json.\n\n' + types.join('\n\n') + '\n')
} finally {
  backend.kill()
}
