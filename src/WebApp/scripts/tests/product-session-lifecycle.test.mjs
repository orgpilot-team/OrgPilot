import assert from 'node:assert/strict'
import test from 'node:test'
import { watchProductSessionLifecycle } from '../../src/app/product-session-lifecycle.ts'

function fixture(t, initialVisibility = 'visible', initialFocus = true, suspended = initialVisibility !== 'visible') {
  const calls = []
  const checks = []
  let focused = initialFocus
  let poll
  const page = Object.assign(new EventTarget(), {
    visibilityState: initialVisibility,
    hasFocus: () => focused,
  })
  const browser = Object.assign(new EventTarget(), {
    setInterval(callback, delay) {
      assert.equal(delay, 30_000)
      poll = callback
      return 1
    },
    clearInterval(id) {
      assert.equal(id, 1)
      poll = undefined
    },
  })
  const bindings = {
    suspend: persisted => calls.push(persisted ? 'history' : 'suspend'),
    resume: () => calls.push('resume'),
    revalidate: () => {
      calls.push('validate')
      let resolve
      const promise = new Promise(done => { resolve = done })
      checks.push({ promise, resolve })
      return promise
    },
  }
  const stop = watchProductSessionLifecycle(browser, page, bindings, suspended)
  t.after(() => stop())

  return {
    calls, checks, stop,
    poll: () => poll?.(),
    setFocus: value => { focused = value },
    event: (type, persisted = false) => browser.dispatchEvent(Object.assign(new Event(type), { persisted })),
    visibility(value) {
      page.visibilityState = value
      page.dispatchEvent(new Event('visibilitychange'))
    },
    async complete(index) {
      checks[index].resolve()
      await checks[index].promise
    },
  }
}

test('window blur keeps the page active and visibility return resumes once', async t => {
  const view = fixture(t)
  view.setFocus(false)
  view.event('blur')
  assert.deepEqual(view.calls, [])
  view.poll()
  assert.deepEqual(view.calls, ['validate'])
  await view.complete(0)

  view.visibility('hidden')
  view.event('focus')
  view.poll()
  assert.deepEqual(view.calls, ['validate', 'suspend'])

  view.visibility('visible')
  assert.deepEqual(view.calls.slice(-2), ['resume', 'validate'])
  view.event('focus')
  view.event('pageshow')
  view.visibility('visible')
  view.poll()
  await view.complete(1)
  view.event('focus')
  assert.equal(view.checks.length, 3)
})

test('a focus event starts a fresh check when no check is pending', async t => {
  const view = fixture(t)
  view.poll()
  view.event('focus')
  assert.deepEqual(view.calls, ['validate'])
  await view.complete(0)
  view.event('focus')
  assert.equal(view.checks.length, 2)
  await view.complete(1)
  view.poll()
  assert.equal(view.checks.length, 3)
})

test('history restoration waits until visible and resumes once', async t => {
  const view = fixture(t)
  view.event('pagehide', true)
  view.event('pageshow', true)
  view.visibility('visible')
  view.event('focus')
  assert.deepEqual(view.calls, ['history', 'resume', 'validate'])

  await view.complete(0)
  view.visibility('hidden')
  view.event('pagehide', true)
  view.event('pageshow', true)
  assert.equal(view.checks.length, 1)
  view.visibility('visible')
  assert.deepEqual(view.calls.slice(-2), ['resume', 'validate'])
})

test('a poll validates the visible page without requiring window focus', async t => {
  const view = fixture(t)
  view.setFocus(false)
  view.poll()
  assert.deepEqual(view.calls, ['validate'])
  view.setFocus(true)
  view.event('blur')
  view.poll()
  assert.equal(view.checks.length, 1)
  view.event('focus')
  assert.equal(view.checks.length, 1)
})

test('initially hidden pages resume once and cleanup removes all event handlers', t => {
  const view = fixture(t, 'hidden')
  view.event('focus')
  view.event('pageshow')
  view.poll()
  assert.deepEqual(view.calls, [])
  view.visibility('visible')
  assert.deepEqual(view.calls, ['resume', 'validate'])
  view.stop()
  view.event('blur')
  view.event('pagehide', true)
  view.visibility('hidden')
  assert.deepEqual(view.calls, ['resume', 'validate'])
})

test('a visible watcher validates on first focus without resuming', t => {
  const view = fixture(t, 'visible', false)
  view.setFocus(true)
  view.event('focus')
  view.event('pageshow')
  assert.deepEqual(view.calls, ['validate'])
})
