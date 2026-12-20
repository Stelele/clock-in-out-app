import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { QueuedPunch } from '@/composables/useOfflineQueue'
import { usePunch } from '@/composables/usePunch'

const mocks = vi.hoisted(() => ({
  getApiClient: vi.fn(),
}))

vi.mock('@/lib/api', () => ({
  getApiClient: mocks.getApiClient,
}))

const UUID_V7 = /^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i

interface PunchRequestOptions {
  body: {
    commandId: string
    ecNumber: string
    kind: string
    reason: string | null
    occurredAt: string
  }
  bodySerializer: () => FormData
}

const lookupResult = (overrides: Partial<{ ecNumber: string; name: string; position: string; status: string }> = {}) => ({
  data: {
    ecNumber: '00312',
    name: 'P. Moyo',
    position: 'Teacher',
    status: 'out',
    ...overrides,
  },
  error: undefined,
  response: new Response(null, { status: 200 }),
})

const punchResult = () => ({
  data: {
    punchId: '01900000-0000-7000-8000-000000000001',
    status: 'In',
  },
  error: undefined,
  response: new Response(null, { status: 200 }),
})

const stubQueue = () => ({
  enqueue: vi.fn<(command: QueuedPunch) => Promise<boolean>>().mockResolvedValue(true),
  start: vi.fn(),
})

const typeDigits = async (
  punch: ReturnType<typeof usePunch>,
  digits: string,
): Promise<void> => {
  for (const digit of digits) {
    await punch.typeEc(digit)
  }
}

describe('usePunch', () => {
  let getMock: ReturnType<typeof vi.fn>
  let postMock: ReturnType<typeof vi.fn>

  beforeEach(() => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date(2026, 11, 19, 7, 12, 0))
    getMock = vi.fn()
    postMock = vi.fn()
    mocks.getApiClient.mockReset()
    mocks.getApiClient.mockReturnValue({ GET: getMock, POST: postMock })
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('moves idle -> typing -> recognised -> success -> reset', async () => {
    const notifyError = vi.fn()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce(punchResult())

    const punch = usePunch({ notifyError })
    expect(punch.state.value).toBe('idle')

    await typeDigits(punch, '0031')
    expect(punch.state.value).toBe('typing')
    expect(punch.ec.value).toBe('0031')
    expect(getMock).not.toHaveBeenCalled()

    await punch.typeEc('2')
    expect(punch.state.value).toBe('recognised')
    expect(punch.current.value).toEqual({
      ecNumber: '00312',
      name: 'P. Moyo',
      position: 'Teacher',
      status: 'out',
    })
    expect(getMock).toHaveBeenCalledWith('/api/staff/lookup', {
      params: { query: { ec: '00312' } },
    })

    await punch.punch('clockin')
    expect(punch.state.value).toBe('success')
    expect(punch.success.value).toEqual({
      title: 'Clocked in',
      time: '07:12',
      bye: 'Have a good day',
    })
    expect(notifyError).not.toHaveBeenCalled()

    expect(postMock.mock.calls[0]?.[0]).toBe('/api/punches')
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    expect(requestOptions.body).toMatchObject({
      ecNumber: '00312',
      kind: 'clockin',
      reason: null,
    })
    expect(requestOptions.body.commandId).toMatch(UUID_V7)
    expect(requestOptions.body.occurredAt).toMatch(
      /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/,
    )

    const form = requestOptions.bodySerializer()
    expect(form.get('CommandId')).toBe(requestOptions.body.commandId)
    expect(form.get('EcNumber')).toBe('00312')
    expect(form.get('Kind')).toBe('clockin')
    expect(form.get('Reason')).toBeNull()
    expect(form.get('OccurredAt')).toBe(requestOptions.body.occurredAt)
    expect(form.get('Photo')).toBeNull()

    vi.advanceTimersByTime(2399)
    expect(punch.state.value).toBe('success')
    vi.advanceTimersByTime(1)
    expect(punch.state.value).toBe('idle')
    expect(punch.ec.value).toBe('')
    expect(punch.current.value).toBeNull()
    expect(punch.success.value).toBeNull()
  })

  it('moves to error state for an unknown EC and recovers on edit', async () => {
    getMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'unknown_ec', message: "Unknown EC number '99999'." },
      response: new Response(null, { status: 404 }),
    })

    const punch = usePunch()
    await typeDigits(punch, '99999')

    expect(punch.state.value).toBe('error')
    expect(punch.error.value).toBe('EC not found — check with the office.')
    expect(punch.current.value).toBeNull()

    punch.backspace()
    expect(punch.state.value).toBe('typing')
    expect(punch.ec.value).toBe('9999')
    expect(punch.error.value).toBe('')

    punch.clear()
    expect(punch.state.value).toBe('idle')
    expect(punch.ec.value).toBe('')
  })

  it('keeps the teacher status and submits an errand reason', async () => {
    getMock.mockResolvedValueOnce(lookupResult({
      ecNumber: '00418',
      name: 'T. Ncube',
      status: 'in',
    }))
    postMock.mockResolvedValueOnce(punchResult())
    const capturePhoto = vi.fn().mockResolvedValue(new Blob(['jpeg'], { type: 'image/jpeg' }))

    const punch = usePunch({ capturePhoto })
    await typeDigits(punch, '00418')
    expect(punch.current.value?.status).toBe('in')

    await punch.punch('errandout', 'Hospital')
    expect(punch.state.value).toBe('success')
    expect(punch.success.value?.title).toBe('Errand out')
    expect(punch.success.value?.bye).toBe('See you soon')

    expect(postMock.mock.calls[0]?.[0]).toBe('/api/punches')
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    const form = requestOptions.bodySerializer()
    expect(form.get('Kind')).toBe('errandout')
    expect(form.get('Reason')).toBe('Hospital')
    expect(form.get('Photo')).toBeNull()
    expect(capturePhoto).not.toHaveBeenCalled()
  })

  it('queues a resolved 5xx direct-punch response with the original command id', async () => {
    const notifyError = vi.fn()
    const notifyQueued = vi.fn()
    const queue = stubQueue()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'service_unavailable', message: 'Unavailable' },
      response: new Response(null, { status: 503 }),
    })

    const punch = usePunch({ notifyError, notifyQueued, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('success')
    expect(notifyError).not.toHaveBeenCalled()
    expect(notifyQueued).toHaveBeenCalledWith('Saved offline — will sync when online')
    expect(queue.enqueue).toHaveBeenCalledTimes(1)
    const queued = queue.enqueue.mock.calls[0]?.[0] as QueuedPunch
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    expect(queued.commandId).toBe(requestOptions.body.commandId)
    expect(queued.commandId).toMatch(UUID_V7)
  })

  it('queues an ambiguous response with the original command id for idempotent retry', async () => {
    const notifyError = vi.fn()
    const notifyQueued = vi.fn()
    const queue = stubQueue()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'network_error' },
    })

    const punch = usePunch({ notifyError, notifyQueued, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('success')
    expect(notifyError).not.toHaveBeenCalled()
    expect(notifyQueued).toHaveBeenCalled()
    const queued = queue.enqueue.mock.calls[0]?.[0] as QueuedPunch
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    expect(queued.commandId).toBe(requestOptions.body.commandId)
  })

  it('surfaces a definite upload rejection instead of queueing a punch that cannot sync', async () => {
    const notifyError = vi.fn()
    const notifyQueued = vi.fn()
    const queue = stubQueue()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'photo_too_large', message: 'Photo is too large.' },
      response: new Response(null, { status: 413 }),
    })

    const punch = usePunch({ notifyError, notifyQueued, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('recognised')
    expect(notifyError).toHaveBeenCalledWith('Photo is too large.')
    expect(notifyQueued).not.toHaveBeenCalled()
    expect(queue.enqueue).not.toHaveBeenCalled()
  })

  it('does not describe a definite server rejection as an unreachable server', async () => {
    const notifyError = vi.fn()
    const queue = stubQueue()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'invalid_punch' },
      response: new Response(null, { status: 400 }),
    })

    const punch = usePunch({ notifyError, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('recognised')
    expect(notifyError).toHaveBeenCalledWith('The server rejected the punch.')
    expect(queue.enqueue).not.toHaveBeenCalled()
  })

  it('queues the punch with its photo and confirms a pending sync when the server is unreachable', async () => {
    const notifyError = vi.fn()
    const notifyQueued = vi.fn()
    const queue = stubQueue()
    const photo = new Blob(['jpeg'], { type: 'image/jpeg' })
    const capturePhoto = vi.fn().mockResolvedValue(photo)
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockRejectedValueOnce(new TypeError('fetch failed'))

    const punch = usePunch({
      notifyError,
      notifyQueued,
      offlineQueue: queue,
      capturePhoto,
    })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('success')
    expect(punch.success.value).toEqual({
      title: 'Clocked in',
      time: '07:12',
      bye: 'Saved offline — will sync when online',
    })
    expect(punch.ec.value).toBe('00312')
    expect(notifyError).not.toHaveBeenCalled()
    expect(notifyQueued).toHaveBeenCalledWith('Saved offline — will sync when online')
    expect(getMock).toHaveBeenCalledTimes(1)

    expect(queue.enqueue).toHaveBeenCalledTimes(1)
    const queued = queue.enqueue.mock.calls[0]?.[0] as QueuedPunch
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    expect(queued.commandId).toBe(requestOptions.body.commandId)
    expect(queued.commandId).toMatch(UUID_V7)
    expect(queued.ecNumber).toBe('00312')
    expect(queued.kind).toBe('clockin')
    expect(queued.reason).toBeUndefined()
    expect(queued.occurredAt).toBe(requestOptions.body.occurredAt)
    expect(queued.photoBlob).toBe(photo)

    vi.advanceTimersByTime(2400)
    expect(punch.state.value).toBe('idle')
  })

  it('captures a photo and sends it as the multipart Photo field', async () => {
    const photo = new Blob(['jpeg-bytes'], { type: 'image/jpeg' })
    const capturePhoto = vi.fn().mockResolvedValue(photo)
    const queue = stubQueue()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce(punchResult())

    const punch = usePunch({ capturePhoto, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('success')
    expect(capturePhoto).toHaveBeenCalledTimes(1)
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    const form = requestOptions.bodySerializer()
    expect(form.get('Photo')).toBeInstanceOf(Blob)
    expect((form.get('Photo') as Blob).size).toBe(photo.size)
    expect(queue.enqueue).not.toHaveBeenCalled()
  })

  it('still punches without a photo when camera capture is unavailable', async () => {
    const capturePhoto = vi.fn().mockResolvedValue(null)
    const queue = stubQueue()
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockResolvedValueOnce(punchResult())

    const punch = usePunch({ capturePhoto, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('success')
    expect(capturePhoto).toHaveBeenCalledTimes(1)
    const requestOptions = postMock.mock.calls[0]?.[1] as PunchRequestOptions
    expect(requestOptions.bodySerializer().get('Photo')).toBeNull()
  })

  it('starts the offline queue when created', () => {
    const queue = stubQueue()
    usePunch({ offlineQueue: queue })
    expect(queue.start).toHaveBeenCalledTimes(1)
  })

  it('falls back to an error toast when queueing the punch fails', async () => {
    const notifyError = vi.fn()
    const notifyQueued = vi.fn()
    const queue = {
      enqueue: vi.fn().mockRejectedValue(new Error('quota exceeded')),
      start: vi.fn(),
    }
    getMock.mockResolvedValueOnce(lookupResult())
    postMock.mockRejectedValueOnce(new TypeError('fetch failed'))

    const punch = usePunch({ notifyError, notifyQueued, offlineQueue: queue })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('idle')
    expect(punch.current.value).toBeNull()
    expect(notifyError).toHaveBeenCalledWith("Couldn't reach the server — try again")
    expect(notifyQueued).not.toHaveBeenCalled()
  })

  it('refreshes the teacher status after a rejected transition', async () => {
    const notifyError = vi.fn()
    getMock
      .mockResolvedValueOnce(lookupResult({ status: 'in' }))
      .mockResolvedValueOnce(lookupResult({ status: 'done' }))
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'invalid_transition', message: 'Already clocked out.' },
      response: new Response(null, { status: 409 }),
    })

    const punch = usePunch({ notifyError })
    await typeDigits(punch, '00312')
    expect(punch.current.value?.status).toBe('in')

    await punch.punch('clockin')

    expect(punch.state.value).toBe('recognised')
    expect(punch.current.value?.status).toBe('done')
    expect(punch.success.value).toBeNull()
    expect(getMock).toHaveBeenCalledTimes(2)
    expect(getMock).toHaveBeenLastCalledWith('/api/staff/lookup', {
      params: { query: { ec: '00312' } },
    })
    expect(notifyError).toHaveBeenCalledWith('Already clocked out.')
  })

  it('clears the stale recognition when the post-rejection refresh fails', async () => {
    const notifyError = vi.fn()
    getMock
      .mockResolvedValueOnce(lookupResult({ status: 'in' }))
      .mockRejectedValueOnce(new TypeError('fetch failed'))
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'invalid_transition', message: 'Already clocked out.' },
      response: new Response(null, { status: 409 }),
    })

    const punch = usePunch({ notifyError })
    await typeDigits(punch, '00312')
    await punch.punch('clockin')

    expect(punch.state.value).toBe('error')
    expect(punch.current.value).toBeNull()
    expect(punch.error.value).toBe("Couldn't reach the server — try again")
  })
})
