export class PresentationReadScope {
  #revision = 0
  #cacheRevision = 0
  #reads = new Map<symbol, Map<string, unknown>>()

  get revision() {
    return this.#revision
  }

  get cacheRevision() {
    return this.#cacheRevision
  }

  clear() {
    this.discardCachedReads()
    this.#revision += 1
  }

  discardCachedReads() {
    this.#reads.clear()
    this.#cacheRevision += 1
  }

  get(resource: symbol, key: string) {
    return this.#reads.get(resource)?.get(key)
  }

  set(resource: symbol, key: string, value: unknown) {
    let reads = this.#reads.get(resource)
    reads?.delete(key)
    if (value === undefined) return
    if (!reads) {
      reads = new Map()
      this.#reads.set(resource, reads)
    }
    reads.set(key, value)
    const oldest = reads.keys().next().value
    if (reads.size > retainedReads && oldest !== undefined) reads.delete(oldest)
  }
}

const retainedReads = 4

export function createPresentationReadCache<Value>() {
  const resource = Symbol()
  return {
    get(scope: PresentationReadScope | null, key: string) {
      return scope?.get(resource, key) as Value | undefined
    },
    set(scope: PresentationReadScope | null, revision: number | undefined, key: string, value: Value | undefined) {
      if (scope && scope.cacheRevision === revision) scope.set(resource, key, value)
    },
  }
}
