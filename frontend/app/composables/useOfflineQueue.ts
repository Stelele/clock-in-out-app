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
  await getApiClient().POST('/api/punches', {
    body: {
      commandId: command.commandId,
      ecNumber: command.ecNumber,
      kind: command.kind,
      reason: command.reason ?? null,
      occurredAt: command.occurredAt,
    },
    bodySerializer: () => buildPunchForm(command),
  })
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

  let dbPromise: Promise<IDBDatabase | null> | null = null
  let flushing: Promise<void> | null = null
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

  const flush = async (): Promise<void> => {
    if (!isOnline()) {
      await refreshCount()
      return
    }
    if (flushing !== null) {
      await flushing
      return
    }

    flushing = (async (): Promise<void> => {
      const db = await getDb()
      if (db === null) {
        return
      }
      const transaction = db.transaction(STORE_NAME, 'readonly')
      const request = transaction.objectStore(STORE_NAME).getAll() as IDBRequest<StoredPunch[]>
      const records = await requestToPromise(request)

      for (const record of records) {
        const { seq, ...command } = record
        try {
          await send(command)
        } catch {
          // Network failed again; keep this item and everything after it for the next flush.
          break
        }
        if (typeof seq === 'number') {
          await deleteRecord(db, seq)
        }
      }
    })()

    try {
      await flushing
      await refreshCount()
    } finally {
      flushing = null
    }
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
