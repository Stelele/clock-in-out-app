import { ref, type Ref } from 'vue'
import { v7 as uuidv7 } from 'uuid'
import { getApiClient } from '@/lib/api'
import {
  buildPunchForm,
  useOfflineQueue,
  type PunchQueue,
  type QueuedPunch,
} from '@/composables/useOfflineQueue'
import { usePhoto } from '@/composables/usePhoto'

export type PunchKind = 'clockin' | 'errandout' | 'errandback' | 'clockout'

export type StaffStatus = 'out' | 'in' | 'errand' | 'done'

export type PunchState =
  | 'idle'
  | 'typing'
  | 'looking-up'
  | 'recognised'
  | 'submitting'
  | 'success'
  | 'error'

export interface CurrentStaff {
  ecNumber: string
  name: string
  position: string
  status: StaffStatus
}

export interface PunchSuccess {
  title: string
  time: string
  bye: string
}

export interface UsePunchOptions {
  notifyError?: (message: string) => void
  notifyQueued?: (message: string) => void
  resetDelayMs?: number
  offlineQueue?: PunchQueue
  capturePhoto?: () => Promise<Blob | null>
}

export interface UsePunchReturn {
  state: Ref<PunchState>
  ec: Ref<string>
  current: Ref<CurrentStaff | null>
  error: Ref<string>
  success: Ref<PunchSuccess | null>
  typeEc: (digit: string) => Promise<void>
  backspace: () => void
  clear: () => void
  punch: (kind: PunchKind, reason?: string) => Promise<void>
  cancel: () => void
}

const EC_LENGTH = 5
const DEFAULT_RESET_DELAY_MS = 2400
const UNKNOWN_EC_MESSAGE = 'EC not found — check with the office.'
const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"
const QUEUED_MESSAGE = 'Saved offline — will sync when online'
const STATUSES_REQUIRING_STAFF_REFRESH = new Set<number>([404, 409, 422])

const SUCCESS_COPY: Record<PunchKind, { title: string; bye: string }> = {
  clockin: { title: 'Clocked in', bye: 'Have a good day' },
  errandout: { title: 'Errand out', bye: 'See you soon' },
  errandback: { title: 'Back from errand', bye: 'Have a good day' },
  clockout: { title: 'Clocked out', bye: 'See you tomorrow' },
}

const toStaffStatus = (value: string): StaffStatus => {
  switch (value.toLowerCase()) {
    case 'in':
      return 'in'
    case 'errand':
      return 'errand'
    case 'done':
      return 'done'
    default:
      return 'out'
  }
}

const formatTime = (date: Date): string => {
  const hours = String(date.getHours()).padStart(2, '0')
  const minutes = String(date.getMinutes()).padStart(2, '0')
  return `${hours}:${minutes}`
}

export const usePunch = (options: UsePunchOptions = {}): UsePunchReturn => {
  const notifyError = options.notifyError ?? ((): void => {})
  const notifyQueued = options.notifyQueued ?? ((): void => {})
  const resetDelayMs = options.resetDelayMs ?? DEFAULT_RESET_DELAY_MS
  const offlineQueue = options.offlineQueue ?? useOfflineQueue({
    onRejected: (_command, message): void => {
      notifyError(message)
    },
  })
  const capturePhoto = options.capturePhoto ?? usePhoto().capturePhoto
  offlineQueue.start()

  const state = ref<PunchState>('idle')
  const ec = ref('')
  const current = ref<CurrentStaff | null>(null)
  const error = ref('')
  const success = ref<PunchSuccess | null>(null)

  let resetTimer: ReturnType<typeof setTimeout> | null = null
  let requestSequence = 0

  const clearResetTimer = (): void => {
    if (resetTimer !== null) {
      clearTimeout(resetTimer)
      resetTimer = null
    }
  }

  const isInputLocked = (): boolean =>
    state.value === 'looking-up'
    || state.value === 'recognised'
    || state.value === 'submitting'
    || state.value === 'success'

  const cancel = (): void => {
    requestSequence += 1
    clearResetTimer()
    ec.value = ''
    current.value = null
    error.value = ''
    success.value = null
    state.value = 'idle'
  }

  const resolveEc = async (ecNumber: string): Promise<void> => {
    const sequence = requestSequence + 1
    requestSequence = sequence
    state.value = 'looking-up'

    try {
      const { data, error: lookupError, response } = await getApiClient().GET('/api/staff/lookup', {
        params: { query: { ec: ecNumber } },
      })
      if (sequence !== requestSequence) {
        return
      }

      if (lookupError === undefined && data !== undefined) {
        current.value = {
          ecNumber: data.ecNumber,
          name: data.name,
          position: data.position,
          status: toStaffStatus(data.status),
        }
        error.value = ''
        state.value = 'recognised'
        return
      }

      current.value = null
      if (response.status === 404) {
        error.value = UNKNOWN_EC_MESSAGE
        state.value = 'error'
        return
      }

      const message = lookupError?.message ?? UNREACHABLE_MESSAGE
      error.value = message
      state.value = 'error'
      notifyError(message)
    } catch {
      if (sequence !== requestSequence) {
        return
      }
      current.value = null
      error.value = UNREACHABLE_MESSAGE
      state.value = 'error'
      notifyError(UNREACHABLE_MESSAGE)
    }
  }

  const typeEc = async (digit: string): Promise<void> => {
    if (!/^[0-9]$/.test(digit) || isInputLocked()) {
      return
    }

    if (state.value === 'error') {
      ec.value = ''
      current.value = null
      error.value = ''
      state.value = 'idle'
    }

    if (ec.value.length >= EC_LENGTH) {
      return
    }

    ec.value += digit
    if (ec.value.length < EC_LENGTH) {
      state.value = 'typing'
      return
    }

    await resolveEc(ec.value)
  }

  const backspace = (): void => {
    if (isInputLocked()) {
      return
    }
    requestSequence += 1
    ec.value = ec.value.slice(0, -1)
    current.value = null
    error.value = ''
    state.value = ec.value.length > 0 ? 'typing' : 'idle'
  }

  const clear = (): void => {
    if (isInputLocked()) {
      return
    }
    requestSequence += 1
    ec.value = ''
    current.value = null
    error.value = ''
    state.value = 'idle'
  }

  const showSuccess = (kind: PunchKind, occurredAt: Date, bye: string): void => {
    const copy = SUCCESS_COPY[kind]
    success.value = {
      title: copy.title,
      time: formatTime(occurredAt),
      bye,
    }
    state.value = 'success'
    clearResetTimer()
    resetTimer = setTimeout(() => {
      resetTimer = null
      cancel()
    }, resetDelayMs)
  }

  const queuePunch = async (
    command: QueuedPunch,
    kind: PunchKind,
    occurredAt: Date,
    sequence: number,
  ): Promise<void> => {
    try {
      await offlineQueue.enqueue(command)
    } catch {
      if (sequence !== requestSequence) {
        return
      }
      notifyError(UNREACHABLE_MESSAGE)
      // Could not even persist the punch locally; return to idle so the teacher can retry.
      cancel()
      return
    }
    if (sequence !== requestSequence) {
      return
    }
    notifyQueued(QUEUED_MESSAGE)
    showSuccess(kind, occurredAt, QUEUED_MESSAGE)
  }

  const punch = async (kind: PunchKind, reason?: string): Promise<void> => {
    const staff = current.value
    if (staff === null || state.value !== 'recognised') {
      return
    }

    const trimmedReason = kind === 'errandout' ? reason?.trim() : undefined
    if (kind === 'errandout' && (trimmedReason === undefined || trimmedReason === '')) {
      return
    }

    const sequence = requestSequence + 1
    requestSequence = sequence
    state.value = 'submitting'
    const occurredAt = new Date()
    const occurredAtIso = occurredAt.toISOString()
    const commandId = uuidv7()

    let photoBlob: Blob | null = null
    if (kind === 'clockin') {
      try {
        photoBlob = await capturePhoto()
      } catch {
        photoBlob = null
      }
    }
    if (sequence !== requestSequence) {
      return
    }

    const command: QueuedPunch = {
      commandId,
      ecNumber: staff.ecNumber,
      kind,
      occurredAt: occurredAtIso,
      ...(trimmedReason !== undefined && trimmedReason !== ''
        ? { reason: trimmedReason }
        : {}),
      ...(photoBlob !== null ? { photoBlob } : {}),
    }

    const browserOffline = typeof navigator !== 'undefined' && navigator.onLine === false
    if (browserOffline) {
      await queuePunch(command, kind, occurredAt, sequence)
      return
    }

    try {
      const { data, error: punchError, response } = await getApiClient().POST('/api/punches', {
        body: {
          commandId,
          ecNumber: staff.ecNumber,
          kind,
          reason: trimmedReason ?? null,
          occurredAt: occurredAtIso,
        },
        bodySerializer: () => buildPunchForm(command),
      })
      if (sequence !== requestSequence) {
        return
      }

      if (punchError !== undefined || data === undefined) {
        const status = response?.status ?? 0
        // A missing response is ambiguous: the server may have applied the punch.
        // Queue with the same commandId so the retry is idempotent.
        const retryable = status === 0 || status >= 500 || status === 408 || status === 429
        if (retryable) {
          await queuePunch(command, kind, occurredAt, sequence)
          return
        }

        const message = punchError?.message
          ?? (status >= 400
            ? 'The server rejected the punch.'
            : 'We could not confirm the punch. Check attendance before retrying.')
        notifyError(message)
        if (STATUSES_REQUIRING_STAFF_REFRESH.has(status)) {
          // The rejection may mean our status is stale (e.g. punched on another device),
          // so refresh from the server before offering another action.
          await resolveEc(staff.ecNumber)
        } else {
          error.value = message
          state.value = 'recognised'
        }
        return
      }

      showSuccess(kind, occurredAt, SUCCESS_COPY[kind].bye)
    } catch {
      if (sequence !== requestSequence) {
        return
      }
      // Server is unreachable; buffer the command (with its unchanged commandId) for later sync.
      await queuePunch(command, kind, occurredAt, sequence)
    }
  }

  return {
    state,
    ec,
    current,
    error,
    success,
    typeEc,
    backspace,
    clear,
    punch,
    cancel,
  }
}
