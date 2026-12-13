// Tab-local loop guard. Stores no credentials or account information.
const loginAttemptKey = 'didrah-login-pending'
type LoginStorage = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>

export function beginAutomaticLogin(storage: LoginStorage): boolean {
  if (storage.getItem(loginAttemptKey) === '1') return false
  storage.setItem(loginAttemptKey, '1')
  return true
}

export function clearAutomaticLogin(storage: LoginStorage): void {
  storage.removeItem(loginAttemptKey)
}
