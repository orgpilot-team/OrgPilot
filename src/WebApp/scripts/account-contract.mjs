import { spawn, spawnSync } from 'node:child_process'
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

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
    DATA_DIR: fileURLToPath(new URL('../../../docs/arka_dataset/', import.meta.url)),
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
  if (schema === true) return 'unknown'
  if (schema === false) return 'never'
  if (schema.$ref?.startsWith('#/components/schemas/')) return schema.$ref.split('/').at(-1)
  if (schema.$ref) throw new Error(`Unsupported external schema reference: ${schema.$ref}`)
  const variants = schema.oneOf ?? schema.anyOf
  if (variants) return variants.map(renderType).join(' | ')
  if (schema.allOf) return schema.allOf.map(part => `(${renderType(part)})`).join(' & ')
  if (Object.hasOwn(schema, 'const')) return JSON.stringify(schema.const)
  if (schema.enum) return schema.enum.map(value => JSON.stringify(value)).join(' | ')
  if (Array.isArray(schema.type)) {
    return schema.type.map(type => renderType({ ...schema, type, nullable: false })).join(' | ')
  }
  const nullable = schema.nullable ? ' | null' : ''
  const type = schema.type ?? (schema.properties || schema.additionalProperties !== undefined ? 'object' : undefined)
  switch (type) {
    case 'object': {
      const properties = Object.entries(schema.properties ?? {}).map(([name, property]) =>
        `  readonly ${JSON.stringify(name)}${schema.required?.includes(name) ? '' : '?'}: ${renderType(property)}`)
      if (properties.length === 0) {
        return (schema.additionalProperties === false ? 'Readonly<Record<string, never>>'
          : `Readonly<Record<string, ${renderType(schema.additionalProperties ?? true)}>>`) + nullable
      }
      if (schema.additionalProperties && schema.additionalProperties !== true) {
        throw new Error('A mixed typed dictionary requires an explicit generator mapping.')
      }
      return `{\n${properties.join('\n')}\n}${nullable}`
    }
    case 'array': return `ReadonlyArray<${renderType(schema.items ?? true)}>${nullable}`
    case 'integer':
    case 'number': return `number${nullable}`
    case 'boolean':
    case 'string':
    case 'null': return `${type}${nullable}`
    // A JsonElement without a constrained schema is unknown, never any.
    case undefined:
      if (Object.keys(schema).every(key => ['title', 'description', 'default', 'example', 'examples', 'nullable', 'deprecated', 'readOnly', 'writeOnly', '$comment'].includes(key))) return 'unknown'
      break
  }
  throw new Error(`Unsupported product schema: ${JSON.stringify(schema)}`)
}

async function update(file, content) {
  const path = new URL(`../src/shared/api/${file}`, import.meta.url)
  if (mode === '--write') await writeFile(path, content)
  else if ((await readFile(path, 'utf8')).replaceAll('\r\n', '\n') !== content) {
    // Show the actual generated delta on CI without changing the tracked artifact
    // or weakening the exact drift gate. Only public contract files are compared.
    const directory = await mkdtemp(resolve(tmpdir(), 'orgpilot-contract-'))
    try {
      const generated = resolve(directory, file)
      await writeFile(generated, content)
      const diff = spawnSync('git', ['diff', '--no-index', '--', fileURLToPath(path), generated],
        { encoding: 'utf8', maxBuffer: 1024 * 1024 })
      if (diff.stdout) console.error(diff.stdout.slice(0, 24000))
    } finally {
      await rm(directory, { recursive: true, force: true })
    }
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
  // This test is a coverage guard, not a second wire authority. The actual shapes
  // and routes always come from the running Backend.
  const expectedOperations = ["GetAccountSession","GetReportVersions","GetReportVersion","GetDashboardAvailableDates","GetDashboardHierarchy","GetDashboardCatalog","GetDashboardScope","GetDashboardWorkload","GetDashboardMetricHistory","GetDashboardPeriodComparison","GetDashboardSalesTarget","GetWorkflowState","SubmitManagerQuestion","GetManagerQuestionHistory","GetManagerQuestionStatus","SubmitManagerDocument","GetManagerDocumentStatus","ReviseManagerDocument","AdoptManagerDocument","GetDecisionWorklist","ProposeDecision","AdoptReportDecision","CloseSignal","ReferSignal","ReviewDecision","UpdateDecisionTask","GetConfigurationAccess","PreviewManagerPriority","ConfirmManagerPriority","PreviewKpiThreshold","ConfirmKpiThreshold","PreviewOrganizationRevision","ConfirmOrganizationRevision","PreviewManagedKpi","ConfirmManagedKpi","GetManagementOrganization","GetManagementKpis","PreviewKpiAvailability","ConfirmKpiAvailability","GetSharedKpiVisualization","PreviewSharedKpiVisualization","ConfirmSharedKpiVisualization","PreviewNativeKpiSql","GetDashboardAdditionalKpis","GetScopedEvidence","GetPinnedEvidenceSource"]
  expectedOperations.push('GetHomeHealth', 'GetHomeSignals', 'GetDecisionDetails', 'GetDecisionImpact')
  const actual = new Set()
  for (const [path, methods] of Object.entries(document.paths ?? {})) {
    if (!path.startsWith('/api/account/')) throw new Error(`Unexpected product route: ${path}`)
    for (const [method, operation] of Object.entries(methods)) {
      if (['get', 'post', 'put', 'patch', 'delete', 'head', 'options'].includes(method)) {
        if (!operation.operationId || actual.has(operation.operationId)) {
          throw new Error(`Missing or duplicate operation ID: ${method} ${path}`)
        }
        actual.add(operation.operationId)
      }
    }
  }
  if (actual.size !== expectedOperations.length || expectedOperations.some(name => !actual.has(name))) {
    throw new Error(`Product operation coverage differs: ${[...actual].join(', ')}`)
  }
  const operation = document.paths?.['/api/account/session']?.get
  if (operation?.operationId !== 'GetAccountSession') throw new Error('Account session operation is missing.')
  const pointTypes = document.components.schemas.ChartPoint.properties.value.type
  if (!Array.isArray(pointTypes) || pointTypes.length !== 2 ||
      !pointTypes.includes('null') || !pointTypes.includes('string') ||
      document.components.schemas.ChartTargetSpec.properties.value.type !== 'string') {
    throw new Error('Lossless decimal response schemas must use strings (nullable only for points).')
  }
  const formalVariants = document.components.schemas.PresentationResponseOfJsonElement.properties.content.oneOf
  if (!formalVariants?.some(schema => schema.title === 'FormalBriefContent' && schema.required?.includes('report_day')) ||
      !formalVariants?.some(schema => schema.title === 'FormalAnswerContent' && schema.required?.includes('question_id'))) {
    throw new Error('The published presentation content must include both canonical formal payload schemas.')
  }
  const schemas = Object.entries(document.components.schemas).sort(([left], [right]) => left.localeCompare(right))
  const types = schemas.map(([name, schema]) => `export type ${name} = ${renderType(schema)}`)
  await update('web-v1.openapi.json', JSON.stringify(document, null, 2) + '\n')
  await update('account-contract.ts', '// Generated from web-v1.openapi.json.\n\n' + types.join('\n\n') + '\n')
} finally {
  backend.kill()
}
