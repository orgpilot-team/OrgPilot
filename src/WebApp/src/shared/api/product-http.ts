import { validateOperationResponse } from './contract-validation.ts'

export class ProductHttpError extends Error {
  readonly status: number
  constructor(status: number) {
    super('Product API: ' + status)
    this.status = status
  }
}

export async function productRequest<T>(operation: string, path: string, signal: AbortSignal,
  options: { body?: unknown; token?: string; accept?: readonly number[]; parseJson?: (json: string) => unknown;
    responseForValidation?: (value: unknown) => unknown } = {}): Promise<T> {
  if (!path.startsWith('/api/account/') || path.startsWith('//')) throw new Error('Invalid product path')
  const write = options.body !== undefined
  if (write && !options.token) throw new Error('Missing anti-forgery token')
  const multipart = options.body instanceof FormData
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (write) {
    headers['X-OrgPilot-Antiforgery'] = options.token!
    if (!multipart) headers['Content-Type'] = 'application/json'
  }
  const response = await fetch(path, {
    method: write ? 'POST' : 'GET', headers, credentials: 'same-origin', cache: 'no-store', redirect: 'manual',
    signal: AbortSignal.any([signal, AbortSignal.timeout(30_000)]),
    body: write ? multipart ? options.body as FormData : JSON.stringify(options.body) : undefined,
  })
  signal.throwIfAborted()
  if (!response.ok && !options.accept?.includes(response.status)) throw new ProductHttpError(response.status)
  const value: unknown = response.status === 204 ? undefined
    : options.parseJson ? options.parseJson(await response.text()) : await response.json()
  signal.throwIfAborted()
  const validationValue = options.responseForValidation ? options.responseForValidation(value) : value
  if (!validateOperationResponse(operation, response.status, validationValue)) throw new Error('Invalid product response')
  return value as T
}

export function productUrl(path: string, values: Record<string, string | number | undefined> = {}) {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(values)) if (value !== undefined) params.set(key, String(value))
  return '/api/account/' + path + (params.size ? '?' + params : '')
}
