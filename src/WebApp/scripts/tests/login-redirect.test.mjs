import assert from 'node:assert/strict'
import { test } from 'node:test'
import { beginAutomaticLogin, clearAutomaticLogin } from '../../src/shared/session/login-redirect.ts'

function tabStorage() {
  const values = new Map()
  return {
    getItem: key => values.get(key) ?? null,
    setItem: (key, value) => values.set(key, value),
    removeItem: key => values.delete(key),
  }
}

test('first unauthorized visit starts login; repeated callback failure does not loop', () => {
  const storage = tabStorage()
  assert.equal(beginAutomaticLogin(storage), true)
  assert.equal(beginAutomaticLogin(storage), false)
})

test('successful session clears guard for logout or later expiry', () => {
  const storage = tabStorage()
  assert.equal(beginAutomaticLogin(storage), true)
  clearAutomaticLogin(storage)
  assert.equal(beginAutomaticLogin(storage), true)
})

test('guard is isolated per browser tab', () => {
  assert.equal(beginAutomaticLogin(tabStorage()), true)
  assert.equal(beginAutomaticLogin(tabStorage()), true)
})
