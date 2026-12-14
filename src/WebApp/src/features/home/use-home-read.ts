import { useEffect, useEffectEvent, useState } from 'react'

export type HomeRead<T> = { kind: 'loading' } | { kind: 'ready'; value: T } | { kind: 'error'; error: unknown }

export function useHomeRead<T>(key: string | null, load: (signal: AbortSignal) => Promise<T>): HomeRead<T> {
  const [result, setResult] = useState<{ key: string; read: HomeRead<T> }>()
  const request = useEffectEvent(load)

  useEffect(() => {
    if (key === null) {
      setResult(undefined)
      return
    }
    const controller = new AbortController()
    setResult({ key, read: { kind: 'loading' } })
    void request(controller.signal).then(
      value => { if (!controller.signal.aborted) setResult({ key, read: { kind: 'ready', value } }) },
      error => { if (!controller.signal.aborted) setResult({ key, read: { kind: 'error', error } }) },
    )
    return () => controller.abort()
  }, [key])

  return key !== null && result?.key === key ? result.read : { kind: 'loading' }
}
