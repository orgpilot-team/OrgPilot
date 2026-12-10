import test from 'node:test'
import assert from 'node:assert/strict'
import { productRequest, productUrl, ProductHttpError } from '../../src/shared/api/product-http.ts'
import { validateOperationResponse } from '../../src/shared/api/contract-validation.ts'

test('product request pins transport to same origin and validates the operation', async t => {
  const signal = new AbortController().signal
  const path = productUrl('configuration/access')
  assert.equal(productUrl('dashboard/scope', { scopeId: 'U/S', after: undefined }), '/api/account/dashboard/scope?scopeId=U%2FS')
  const fetch = t.mock.method(globalThis, 'fetch', async (url, init) => {
    assert.equal(url, path)
    assert.equal(init.credentials, 'same-origin')
    assert.equal(init.cache, 'no-store')
    assert.equal(init.redirect, 'manual')
    assert.equal(init.method, 'GET')
    return new Response(null, {status:204})
  })
  await assert.rejects(productRequest('unknown',path,signal), /Invalid product response/)
  await assert.rejects(productRequest('unknown','https://other.invalid/api/account/session',signal), /Invalid product path/)
  await assert.rejects(productRequest('unknown',path,signal,{body:{}}), /Missing anti-forgery/)
  assert.equal(fetch.mock.callCount(),1)
})
test('unavailable product data does not invoke a mock or silently become successful', async t => {
  t.mock.method(globalThis,'fetch',async()=>new Response(null,{status:403}))
  await assert.rejects(productRequest('GetDashboardScope','/api/account/dashboard/scope?scopeId=ORG',
    new AbortController().signal), error => error instanceof ProductHttpError && error.status===403)
})
test('new scoped endpoints reject missing envelope fields and expose authorization errors', () => {
  for (const operation of ['GetDashboardCatalog','GetDashboardScope','GetDashboardWorkload','GetManagerQuestionHistory']) {
    assert.equal(validateOperationResponse(operation,200,{}),false)
    assert.equal(validateOperationResponse(operation,403,undefined),true)
  }
})
