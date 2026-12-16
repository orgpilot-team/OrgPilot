type SessionLifecycle = {
  suspend: (persisted: boolean) => void
  resume: () => void
  revalidate: () => Promise<void>
}

export function watchProductSessionLifecycle(browser: Window, page: Document, lifecycle: SessionLifecycle, suspended: boolean) {
  let resumeNeeded = suspended
  let pending: Promise<void> | undefined

  function validateSession() {
    const check = lifecycle.revalidate()
    pending = check
    function settled() {
      if (pending === check) pending = undefined
    }
    void check.then(settled, settled)
  }

  function suspend(persisted = false) {
    resumeNeeded = true
    lifecycle.suspend(persisted)
  }

  function resume() {
    if (!resumeNeeded || page.visibilityState !== 'visible') return
    resumeNeeded = false
    lifecycle.resume()
    // A poll started before this transition cannot validate the return to the page.
    validateSession()
  }

  function visibilityChanged() {
    if (page.visibilityState === 'visible') resume()
    else suspend()
  }

  function pageHide(event: PageTransitionEvent) {
    if (event.persisted) suspend(true)
  }

  function checkForeground() {
    if (page.visibilityState !== 'visible') return
    if (resumeNeeded) resume()
    else if (!pending) validateSession()
  }

  browser.addEventListener('focus', checkForeground)
  browser.addEventListener('pageshow', resume)
  browser.addEventListener('pagehide', pageHide)
  page.addEventListener('visibilitychange', visibilityChanged)
  const timer = browser.setInterval(checkForeground, 30_000)

  return () => {
    browser.removeEventListener('focus', checkForeground)
    browser.removeEventListener('pageshow', resume)
    browser.removeEventListener('pagehide', pageHide)
    page.removeEventListener('visibilitychange', visibilityChanged)
    browser.clearInterval(timer)
  }
}
