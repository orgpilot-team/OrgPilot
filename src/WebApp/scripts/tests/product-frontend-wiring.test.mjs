import test from 'node:test'
import assert from 'node:assert/strict'
import { productRequest, productUrl, ProductHttpError } from '../../src/shared/api/product-http.ts'
import { validateOperationResponse } from '../../src/shared/api/contract-validation.ts'
import { pollJob } from '../../src/features/assistant/assistant-backend-api.ts'
import { questionContext } from '../../src/features/assistant/question-context.ts'
import { documentAccept, documentAttachmentIssue } from '../../src/features/assistant/document-attachment.ts'
import { createPresentationReadCache, PresentationReadScope } from '../../src/shared/session/presentation-read-cache.ts'

test('a presentation cache isolates requests, features, and session lifetimes', () => {
  const dashboard = createPresentationReadCache()
  const workflow = createPresentationReadCache()
  const scope = new PresentationReadScope()
  const original = scope.cacheRevision

  dashboard.set(scope, original, 'latest', 'dashboard result')
  workflow.set(scope, original, 'latest', 'workflow result')
  workflow.set(scope, original, 'older-revision', 'historical workflow result')

  assert.equal(dashboard.get(scope, 'latest'), 'dashboard result')
  assert.equal(workflow.get(scope, 'latest'), 'workflow result')
  assert.equal(workflow.get(scope, 'older-revision'), 'historical workflow result')
  assert.equal(workflow.get(scope, 'different-revision'), undefined)
  assert.equal(dashboard.get(new PresentationReadScope(), 'latest'), undefined)

  scope.clear()
  dashboard.set(scope, original, 'latest', 'late response')
  assert.equal(dashboard.get(scope, 'latest'), undefined)
  assert.equal(workflow.get(scope, 'latest'), undefined)
  dashboard.set(scope, scope.cacheRevision, 'latest', 'fresh result')
  dashboard.set(scope, scope.cacheRevision, 'latest', undefined)
  assert.equal(dashboard.get(scope, 'latest'), undefined)

  const activeRead = scope.revision
  const beforeBlur = scope.cacheRevision
  scope.discardCachedReads()
  dashboard.set(scope, beforeBlur, 'latest', 'response from before blur')
  assert.equal(scope.revision, activeRead)
  assert.equal(dashboard.get(scope, 'latest'), undefined)
})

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

test('terminal jobs stop polling without a second HTTP call', async () => {
  const seen = []
  let calls = 0
  const outcome = await pollJob(async () => { calls++; return { state: 'succeeded' } },
    value => seen.push(value.state), new AbortController().signal)
  assert.equal(outcome, 'settled')
  assert.equal(calls, 1)
  assert.deepEqual(seen, ['succeeded'])
})

test('a polling deadline aborts an in-flight read without cancelling the durable job', async () => {
  const deadline = new AbortController()
  let updates = 0
  const outcome = await pollJob(signal => {
    assert.equal(signal.aborted, false)
    return new Promise((resolve, reject) => {
      signal.addEventListener('abort', () => reject(signal.reason), { once: true })
      deadline.abort()
    })
  }, () => { updates++ }, new AbortController().signal, deadline.signal)
  assert.equal(outcome, 'expired')
  assert.equal(updates, 0)
})

test('navigation cancellation never publishes a late result', async () => {
  const navigation = new AbortController()
  let updates = 0
  await assert.rejects(pollJob(async () => {
    navigation.abort()
    return { state: 'succeeded' }
  }, () => { updates++ }, navigation.signal), { name: 'AbortError' })
  assert.equal(updates, 0)
})


test('conversation routing keeps authorized historical scope and immutable snapshot', () => {
  const dashboard = {scopeId:'ORG',snapshotId:'current',visibleScopes:[{id:'ORG'},{id:'U1'}]}
  const request = {conversation:null,scope:'U1',snapshot:'historical'}
  assert.deepEqual(questionContext(dashboard,undefined,request),{scopeId:'U1',snapshotId:'historical'})
  assert.equal(questionContext(dashboard,undefined,{...request,scope:'other'}),null)
  assert.equal(questionContext(dashboard,undefined,{...request,conversation:'unknown'}),null)
  const entry = {conversationId:'saved',scopeId:'U1',snapshotId:'historical'}
  assert.deepEqual(questionContext(dashboard,entry,{conversation:'saved',scope:null,snapshot:null}),{scopeId:'U1',snapshotId:'historical'})
  assert.equal(questionContext(dashboard,entry,{conversation:'saved',scope:'ORG',snapshot:null}),null)
  assert.equal(questionContext(dashboard,entry,{conversation:'saved',scope:null,snapshot:'current'}),null)
  assert.deepEqual(questionContext(dashboard,undefined,{conversation:null,scope:null,snapshot:null}),{scopeId:'ORG',snapshotId:'current'})
})


test('document selection follows the approved Markdown and CSV parser contract', () => {
  assert.equal(documentAccept,'.md,.markdown,.csv')
  for (const name of ['note.md','note.MARKDOWN','table.CSV']) {
    assert.equal(documentAttachmentIssue([{name,size:1}]),null)
  }
  for (const name of ['note.txt','note.pdf','note.docx','note.md.exe','note']) {
    assert.notEqual(documentAttachmentIssue([{name,size:1}]),null)
  }
  assert.notEqual(documentAttachmentIssue([{name:'note.md',size:0}]),null)
  assert.notEqual(documentAttachmentIssue([]),null)
  assert.notEqual(documentAttachmentIssue([{name:'a.md',size:1},{name:'b.csv',size:1}]),null)
})
