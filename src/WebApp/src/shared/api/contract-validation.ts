import document from './web-v1.openapi.json' with { type: 'json' }

type Schema = boolean | {
  readonly $ref?: string
  readonly type?: string | readonly string[]
  readonly properties?: Readonly<Record<string, Schema>>
  readonly required?: readonly string[]
  readonly additionalProperties?: Schema
  readonly items?: Schema
  readonly oneOf?: readonly Schema[]
  readonly anyOf?: readonly Schema[]
  readonly allOf?: readonly Schema[]
  readonly enum?: readonly unknown[]
  readonly const?: unknown
  readonly nullable?: boolean
  readonly title?: string
  readonly format?: string
  readonly pattern?: string
  readonly minimum?: number
  readonly maximum?: number
  readonly minItems?: number
  readonly maxItems?: number
  readonly minLength?: number
  readonly maxLength?: number
}
type Operation = { operationId?: string; responses?: Record<string, {
  content?: { 'application/json'?: { schema?: Schema } }
}> }
const contract = document as unknown as {
  components: { schemas: Record<string, Schema> }
  paths: Record<string, Record<string, Operation>>
}
const schemas = contract.components.schemas
const operations = new Map<string, Operation>()
for (const methods of Object.values(contract.paths)) {
  for (const operation of Object.values(methods)) {
    if (operation.operationId) operations.set(operation.operationId, operation)
  }
}

// A bounded validator for the actual published OpenAPI 3.1 schema vocabulary.
// This is deliberately not a general JSON Schema implementation. A newly emitted
// unsupported assertion fails the CI schema audit and fails closed at runtime.
const keywords = new Set([
  '$ref', 'type', 'properties', 'required', 'additionalProperties', 'items',
  'oneOf', 'anyOf', 'allOf', 'enum', 'const', 'nullable', 'format', 'pattern',
  'minimum', 'maximum', 'minItems', 'maxItems', 'minLength', 'maxLength',
  'title', 'description', 'default', 'example', 'examples', 'deprecated',
  'readOnly', 'writeOnly', '$comment',
])
const formats = new Set(['date', 'date-time', 'uuid', 'int32', 'int64', 'float', 'double', 'binary'])
const types = new Set(['null', 'string', 'number', 'integer', 'boolean', 'object', 'array'])
const maxDepth = 64
const maxNodes = 300_000

export function isRecord(value: unknown): value is Record<string, unknown> {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return false
  const prototype = Object.getPrototypeOf(value)
  return prototype === Object.prototype || prototype === null
}

function resolveRef(ref: string): Schema | undefined {
  const prefix = '#/components/schemas/'
  if (!ref.startsWith(prefix)) return undefined
  const name = ref.slice(prefix.length)
  return Object.hasOwn(schemas, name) ? schemas[name] : undefined
}

function knownSchema(schema: Exclude<Schema, boolean>): boolean {
  return Object.keys(schema).every(key => keywords.has(key)) &&
    (!schema.format || formats.has(schema.format)) &&
    (typeof schema.type === 'string' ? [schema.type] : schema.type ?? []).every(type => types.has(type))
}

function audit(schema: Schema, seen: Set<Schema>): void {
  if (typeof schema === 'boolean' || seen.has(schema)) return
  seen.add(schema)
  if (!knownSchema(schema)) throw new Error('Unsupported product schema assertion or format.')
  if (schema.pattern) new RegExp(schema.pattern, 'u')
  if (schema.$ref) {
    const target = resolveRef(schema.$ref)
    if (target === undefined) throw new Error('Unresolved product schema reference.')
    audit(target, seen)
  }
  for (const child of Object.values(schema.properties ?? {})) audit(child, seen)
  if (schema.items !== undefined) audit(schema.items, seen)
  if (schema.additionalProperties !== undefined) audit(schema.additionalProperties, seen)
  for (const child of [...schema.oneOf ?? [], ...schema.anyOf ?? [], ...schema.allOf ?? []]) audit(child, seen)
}

export function assertContractVocabulary(): void {
  const seen = new Set<Schema>()
  for (const schema of Object.values(schemas)) audit(schema, seen)
  for (const operation of operations.values()) {
    for (const response of Object.values(operation.responses ?? {})) {
      const schema = response.content?.['application/json']?.schema
      if (schema !== undefined) audit(schema, seen)
    }
  }
}

function jsonData(value: unknown, budget: { nodes: number }, depth = 0): boolean {
  if (--budget.nodes < 0 || depth > maxDepth) return false
  if (value === null || typeof value === 'string' || typeof value === 'boolean') return true
  if (typeof value === 'number') return Number.isFinite(value)
  if (Array.isArray(value)) return value.length <= budget.nodes &&
    value.every(item => jsonData(item, budget, depth + 1))
  return isRecord(value) && Object.values(value).every(item => jsonData(item, budget, depth + 1))
}

function matchesType(type: string, value: unknown): boolean {
  switch (type) {
    case 'null': return value === null
    case 'object': return isRecord(value)
    case 'array': return Array.isArray(value)
    case 'integer': return typeof value === 'number' && Number.isInteger(value)
    case 'number': return typeof value === 'number' && Number.isFinite(value)
    case 'string': return typeof value === 'string'
    case 'boolean': return typeof value === 'boolean'
    default: return false
  }
}

function dateOnly(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value.startsWith('0000-')) return false
  const date = new Date(value + 'T00:00:00Z')
  return Number.isFinite(date.valueOf()) && date.toISOString().slice(0, 10) === value
}

function matchesFormat(format: string, value: unknown): boolean {
  if (typeof value === 'string') {
    if (format === 'date') return dateOnly(value)
    if (format === 'date-time') return dateOnly(value.slice(0, 10)) &&
      /^\d{4}-\d{2}-\d{2}T(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d+)?(?:Z|[+-](?:[01]\d|2[0-3]):[0-5]\d)$/i.test(value) &&
      Number.isFinite(Date.parse(value))
    if (format === 'uuid') return /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(value)
    if (format === 'int32' || format === 'int64') {
      if (!/^-?(?:0|[1-9]\d*)$/.test(value) || value.length > 21) return false
      const integer = BigInt(value)
      return format === 'int32' ? integer >= -2147483648n && integer <= 2147483647n :
        integer >= -9223372036854775808n && integer <= 9223372036854775807n
    }
  }
  if (typeof value === 'number') {
    if (format === 'int32') return Number.isInteger(value) && value >= -2147483648 && value <= 2147483647
    if (format === 'int64') return Number.isSafeInteger(value)
    if (format === 'float' || format === 'double') return Number.isFinite(value)
  }
  // Formats constrain their applicable primitive type, not null or an alternative.
  return true
}

function equalPrimitive(left: unknown, right: unknown): boolean {
  // The emitted enum/const assertions contain only primitives.
  return (left === null || typeof left !== 'object') && left === right
}

function conforms(schema: Schema, value: unknown, budget: { nodes: number }, depth = 0): boolean {
  if (--budget.nodes < 0 || depth > maxDepth) return false
  if (typeof schema === 'boolean') return schema
  if (!knownSchema(schema)) return false
  const child = (part: Schema, item: unknown) => conforms(part, item, budget, depth + 1)
  if (schema.$ref) {
    const target = resolveRef(schema.$ref)
    if (target === undefined || !child(target, value)) return false
  }
  if (schema.nullable && value === null) return true
  const permitted = typeof schema.type === 'string' ? [schema.type] : schema.type
  if (permitted && !permitted.some(type => matchesType(type, value))) return false
  if (schema.enum && !schema.enum.some(item => equalPrimitive(item, value))) return false
  if (Object.hasOwn(schema, 'const') && !equalPrimitive(schema.const, value)) return false
  if (schema.oneOf && schema.oneOf.filter(part => child(part, value)).length !== 1) return false
  if (schema.anyOf && !schema.anyOf.some(part => child(part, value))) return false
  if (schema.allOf && !schema.allOf.every(part => child(part, value))) return false
  if (schema.format && !matchesFormat(schema.format, value)) return false
  if (typeof value === 'string') {
    if (schema.pattern && !new RegExp(schema.pattern, 'u').test(value)) return false
    if (schema.minLength !== undefined && [...value].length < schema.minLength) return false
    if (schema.maxLength !== undefined && [...value].length > schema.maxLength) return false
  }
  if (typeof value === 'number' && (
    schema.minimum !== undefined && value < schema.minimum ||
    schema.maximum !== undefined && value > schema.maximum)) return false
  if (Array.isArray(value)) {
    if (schema.minItems !== undefined && value.length < schema.minItems ||
        schema.maxItems !== undefined && value.length > schema.maxItems) return false
    if (schema.items !== undefined && !value.every(item => child(schema.items!, item))) return false
  }
  if (isRecord(value)) {
    if (schema.required?.some(name => !Object.hasOwn(value, name))) return false
    for (const [name, item] of Object.entries(value)) {
      if (schema.properties && Object.hasOwn(schema.properties, name)) {
        if (!child(schema.properties[name], item)) return false
      } else if (schema.additionalProperties !== undefined && !child(schema.additionalProperties, item)) {
        return false
      }
    }
  }
  return budget.nodes >= 0
}

function validate(schema: Schema, value: unknown): boolean {
  return jsonData(value, { nodes: maxNodes }) && conforms(schema, value, { nodes: maxNodes })
}

export function validateComponent(name: string, value: unknown): boolean {
  return Object.hasOwn(schemas, name) && validate(schemas[name], value)
}

export function validateOperationResponse(operationId: string, status: number, value: unknown): boolean {
  const response = operations.get(operationId)?.responses?.[String(status)]
  if (!response) return false
  const schema = response.content?.['application/json']?.schema
  return schema === undefined ? value === undefined : validate(schema, value)
}

export function validateFormalContent(kind: 'report' | 'answer', value: unknown): boolean {
  const envelope = schemas.PresentationResponseOfJsonElement
  if (typeof envelope === 'boolean' || !envelope) return false
  const content = envelope.properties?.content
  if (!content || typeof content === 'boolean') return false
  const title = kind === 'report' ? 'FormalBriefContent' : 'FormalAnswerContent'
  const matches = content.oneOf?.filter(part => typeof part !== 'boolean' && part.title === title)
  return matches?.length === 1 && validate(matches[0], value)
}
