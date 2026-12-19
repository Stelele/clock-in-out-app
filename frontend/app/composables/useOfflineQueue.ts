import { ref, type Ref } from 'vue'
import { getApiClient } from '@/lib/api'
import type { PunchKind } from '@/composables/usePunch'

export interface QueuedPunch {
  commandId: string
  ecNumber: string
  kind: PunchKind
  reason?: string
  occurredAt: string
  photoBlob?: Blob
}

interface StoredPunch extends QueuedPunch {
  seq?: number
}

export interface PunchQueue {
  enqueue: (command: QueuedPunch) => Promise<boolean>
  flush: () => Promise<void>
  start: () => void
  stop: () => void
}

export interface UseOfflineQueueOptions {
  dbName?: string
  send?: (command: QueuedPunch) => Promise<void>
  onRejected?: (command: QueuedPunch, message: string) => void
}

/** A definite business rejection from the server (e.g. 409/404/422). Retrying will not help. */
export class PunchCommandRejectedError extends Error {
  readonly status: number
  readonly code?: string

  constructor(message: string, status: number, code?: string) {
    super(message)
    this.name = 'PunchCommandRejectedError'
    this.status = status
    this.code = code
  }
}

export interface UseOfflineQueueReturn extends PunchQueue {
  pendingCount: Ref<number>
  refreshCount: () => Promise<void>
}

const DEFAULT_DB_NAME = 'clock-in-outbox'
const DB_VERSION = 1
const STORE_NAME = 'punch-outbox'
const COMMAND_ID_INDEX = 'commandId'

export const buildPunchForm = (command: QueuedPunch): FormData => {
  const form = new FormData()
  form.append('CommandId', command.commandId)
  form.append('EcNumber', command.ecNumber)
  form.append('Kind', command.kind)
  if (command.reason !== undefined && command.reason !== '') {
    form.append('Reason', command.reason)
  }
  form.append('OccurredAt', command.occurredAt)
  if (command.photoBlob !== undefined) {
    const extension = command.photoBlob.type === 'image/png' ? 'png' : 'jpg'
    form.append('Photo', command.photoBlob, `photo.${extension}`)
  }
  return form
}

export const postPunchCommand = async (command: QueuedPunch): Promise<void> => {
  const { data, error, response } = await getApiClient().POST('/api/punches', {
    body: {
      commandId: command.commandId,
      ecNumber: command.ecNumber,
      kind: command.kind,
      reason: command.reason ?? null,
      occurredAt: command.occurredAt,
    },
    bodySerializer: () => buildPunchForm(command),
  })
  if (error === undefined && data !== undefined) {
    return
  }

  const status = response?.status ?? 0
  const message = error?.message ?? `Punch sync failed (${status})`
  // Only definite business rejections are terminal; a 5xx (or ambiguous response) must keep
  // the queued record so it is retried once the server recovers.
  const isBusinessRejection = status >= 400 && status < 500 && status !== 408 && status !== 429
  if (isBusinessRejection) {
    throw new PunchCommandRejectedError(message, status, error?.code)
  }
  throw new Error(message)
}

const requestToPromise = <T>(request: IDBRequest<T>): Promise<T> =>
  new Promise<T>((resolve, reject) => {
    request.onsuccess = () => resolve(request.result)
    request.onerror = () => reject(request.error ?? new Error('IndexedDB request failed'))
  })

const openDatabase = (name: string): Promise<IDBDatabase | null> => {
  if (typeof indexedDB === 'undefined') {
    return Promise.resolve(null)
  }
  return new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(name, DB_VERSION)
    request.onupgradeneeded = () => {
      const db = request.result
      if (!db.objectStoreNames.contains(STORE_NAME)) {
        const store = db.createObjectStore(STORE_NAME, { keyPath: 'seq', autoIncrement: true })
        store.createIndex(COMMAND_ID_INDEX, 'commandId', { unique: true })
      }
    }
    request.onsuccess = () => resolve(request.result)
    request.onerror = () => reject(request.error ?? new Error('Failed to open offline queue'))
    request.onblocked = () => reject(new Error('Offline queue open blocked'))
  })
}

const isOnline = (): boolean =>
  typeof navigator === 'undefined' || navigator.onLine !== false

export const useOfflineQueue = (options: UseOfflineQueueOptions = {}): UseOfflineQueueReturn => {
  const dbName = options.dbName ?? DEFAULT_DB_NAME
  const send = options.send ?? postPunchCommand
  const onRejected = options.onRejected ?? ((command: QueuedPunch, message: string): void => {
    console.warn(`Dropped queued punch ${command.commandId}: ${message}`)
  })

  let dbPromise: Promise<IDBDatabase | null> | null = null
  let flushChain: Promise<void> = Promise.resolve()
  let started = false
  let countRequest = 0
  const pendingCount = ref(0)

  const getDb = (): Promise<IDBDatabase | null> => {
    if (dbPromise === null) {
      dbPromise = openDatabase(dbName).catch((error) => {
        dbPromise = null
        throw error
      })
    }
    return dbPromise
  }

  const refreshCount = async (): Promise<void> => {
    const token = countRequest + 1
    countRequest = token
    try {
      const db = await getDb()
      if (db === null) {
        if (token === countRequest) {
          pendingCount.value = 0
        }
        return
      }
      const transaction = db.transaction(STORE_NAME, 'readonly')
      const count = await requestToPromise(transaction.objectStore(STORE_NAME).count())
      if (token === countRequest) {
        pendingCount.value = count
      }
    } catch {
      // Keep the last known count; queue operations themselves surface errors.
    }
  }

  const enqueue = async (command: QueuedPunch): Promise<boolean> => {
    const db = await getDb()
    if (db === null) {
      throw new Error('IndexedDB is unavailable')
    }

    const added = await new Promise<boolean>((resolve, reject) => {
      const transaction = db.transaction(STORE_NAME, 'readwrite')
      const store = transaction.objectStore(STORE_NAME)
      const lookup = store.index(COMMAND_ID_INDEX).get(command.commandId)
      let inserted = false

      lookup.onsuccess = () => {
        if (lookup.result !== undefined) {
          return
        }
        try {
          const record: StoredPunch = { ...command }
          store.add(record)
          inserted = true
        } catch (error) {
          reject(error)
        }
      }
      lookup.onerror = () => reject(lookup.error ?? new Error('Offline queue lookup failed'))
      transaction.oncomplete = () => resolve(inserted)
      transaction.onerror = () => reject(transaction.error ?? new Error('Offline queue write failed'))
      transaction.onabort = () => reject(transaction.error ?? new Error('Offline queue write aborted'))
    })

    await refreshCount()
    if (added && isOnline()) {
      // The browser may think it is online while the server is temporarily down; kick off a
      // best-effort flush so the newly queued punch still syncs without waiting for an online event.
      void flush().catch(() => {})
    }
    return added
  }

  const deleteRecord = (db: IDBDatabase, seq: number): Promise<void> =>
    new Promise<void>((resolve, reject) => {
      const transaction = db.transaction(STORE_NAME, 'readwrite')
      transaction.objectStore(STORE_NAME).delete(seq)
      transaction.oncomplete = () => resolve()
      transaction.onerror = () => reject(transaction.error ?? new Error('Offline queue delete failed'))
      transaction.onabort = () => reject(transaction.error ?? new Error('Offline queue delete aborted'))
    })

  const notifyRejected = (command: QueuedPunch, message: string): void => {
    try {
      onRejected(command, message)
    } catch {
      // A reporting failure must not stop the rest of the outbox from being processed.
    }
  }

  const flushOnce = async (): Promise<void> => {
    const db = await getDb()
    if (db === null) {
      return
    }
    const transaction = db.transaction(STORE_NAME, 'readonly')
    const request = transaction.objectStore(STORE_NAME).getAll() as IDBRequest<StoredPunch[]>
    const records = await requestToPromise(request)

    for (const record of records) {
      const { seq, ...command } = record
      let discard = false
      try {
        await send(command)
        discard = true
      } catch (error) {
        if (error instanceof PunchCommandRejectedError) {
          // Definite business rejection: drop it but surface the reason; continue with the next.
          notifyRejected(command, error.message)
          discard = true
        } else {
          // Network/5xx failed again; keep this item and everything after it for the next flush.
          break
        }
      }
      if (discard && typeof seq === 'number') {
        await deleteRecord(db, seq)
      }
    }
  }

  const flush = (): Promise<void> => {
    if (!isOnline()) {
      return refreshCount()
    }
    // Serialize flushes in a chain so a pass requested while another is in flight (e.g. an item
    // enqueued mid-flush) runs afterwards and picks up the newly queued items.
    const pass = flushChain.then(async (): Promise<void> => {
      if (!isOnline()) {
        return
      }
      await flushOnce()
      await refreshCount()
    })
    flushChain = pass.catch(() => {})
    return pass
  }

  const handleOnline = (): void => {
    void flush().catch(() => {})
  }

  const start = (): void => {
    if (started) {
      return
    }
    started = true
    if (typeof window !== 'undefined') {
      window.addEventListener('online', handleOnline)
    }
    void refreshCount()
    if (isOnline()) {
      void flush().catch(() => {})
    }
  }

  const stop = (): void => {
    if (!started) {
      return
    }
    started = false
    if (typeof window !== 'undefined') {
      window.removeEventListener('online', handleOnline)
    }
  }

  return {
    pendingCount,
    enqueue,
    flush,
    start,
    stop,
    refreshCount,
  }
}
