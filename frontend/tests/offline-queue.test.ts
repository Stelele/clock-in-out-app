import { IDBFactory } from 'fake-indexeddb'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { QueuedPunch } from '@/composables/useOfflineQueue'

const mocks = vi.hoisted(() => ({
  getApiClient: vi.fn(),
}))

vi.mock('@/lib/api', () => ({
  getApiClient: mocks.getApiClient,
}))

const { useOfflineQueue } = await import('@/composables/useOfflineQueue')

const makeCommand = (overrides: Partial<QueuedPunch> = {}): QueuedPunch => ({
  commandId: '01900000-0000-7000-8000-000000000001',
  ecNumber: '00312',
  kind: 'clockin',
  occurredAt: '2026-12-19T07:12:00.000Z',
  ...overrides,
})

const commandAt = (n: number): QueuedPunch => makeCommand({
  commandId: `01900000-0000-7000-8000-00000000000${n}`,
})

const stubEnv = (online: boolean): { nav: { onLine: boolean }; target: EventTarget } => {
  const nav = { onLine: online }
  const target = new EventTarget()
  vi.stubGlobal('navigator', nav)
  vi.stubGlobal('window', {
    addEventListener: target.addEventListener.bind(target),
    removeEventListener: target.removeEventListener.bind(target),
  })
  return { nav, target }
}

describe('useOfflineQueue', () => {
  let dbCounter = 0
  const dbName = (): string => `clock-in-outbox-test-${dbCounter++}`
  let postMock: ReturnType<typeof vi.fn>

  beforeEach(() => {
    vi.stubGlobal('indexedDB', new IDBFactory())
    postMock = vi.fn()
    mocks.getApiClient.mockReset()
    mocks.getApiClient.mockReturnValue({ POST: postMock })
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('enqueues while offline and flushes in order with unchanged commandId on online', async () => {
    const { nav, target } = stubEnv(false)
    const send = vi.fn().mockResolvedValue(undefined)
    const photo = new Blob(['jpeg-bytes'], { type: 'image/jpeg' })
    const first = makeCommand({ commandId: 'id-1', reason: 'Hospital', photoBlob: photo })
    const second = makeCommand({ commandId: 'id-2', ecNumber: '00418', kind: 'clockout' })

    const queue = useOfflineQueue({ dbName: dbName(), send })
    queue.start()

    expect(await queue.enqueue(first)).toBe(true)
    expect(await queue.enqueue(second)).toBe(true)
    expect(queue.pendingCount.value).toBe(2)
    expect(send).not.toHaveBeenCalled()

    nav.onLine = true
    target.dispatchEvent(new Event('online'))

    await vi.waitFor(() => {
      expect(queue.pendingCount.value).toBe(0)
    })

    expect(send).toHaveBeenCalledTimes(2)
    const sent = send.mock.calls.map(call => call[0] as QueuedPunch)
    expect(sent.map(c => c.commandId)).toEqual(['id-1', 'id-2'])
    expect(sent[0]).toMatchObject({
      commandId: 'id-1',
      ecNumber: '00312',
      kind: 'clockin',
      reason: 'Hospital',
      occurredAt: '2026-12-19T07:12:00.000Z',
    })
    expect(sent[0]?.photoBlob).toBeInstanceOf(Blob)
    expect(sent[0]?.photoBlob?.size).toBe(photo.size)
    expect(sent[0]).not.toHaveProperty('seq')
    expect(sent[1]).toMatchObject({
      commandId: 'id-2',
      ecNumber: '00418',
      kind: 'clockout',
    })
    expect(sent[1]?.photoBlob).toBeUndefined()
    queue.stop()
  })

  it('skips a duplicate commandId when enqueuing', async () => {
    stubEnv(false)
    const send = vi.fn().mockResolvedValue(undefined)
    const queue = useOfflineQueue({ dbName: dbName(), send })
    const original = makeCommand({ commandId: 'dup-1', reason: 'First' })
    const duplicate = makeCommand({ commandId: 'dup-1', reason: 'Second' })

    expect(await queue.enqueue(original)).toBe(true)
    expect(await queue.enqueue(duplicate)).toBe(false)
    expect(queue.pendingCount.value).toBe(1)

    await queue.flush()
    expect(send).not.toHaveBeenCalled()

    const { nav } = stubEnv(true)
    nav.onLine = true
    await queue.flush()

    expect(send).toHaveBeenCalledTimes(1)
    expect((send.mock.calls[0]?.[0] as QueuedPunch).reason).toBe('First')
    expect(queue.pendingCount.value).toBe(0)
  })

  it('keeps failed and remaining items in order when a send throws', async () => {
    stubEnv(false)
    const send = vi.fn()
      .mockRejectedValueOnce(new TypeError('fetch failed'))
      .mockResolvedValue(undefined)
    const queue = useOfflineQueue({ dbName: dbName(), send })

    await queue.enqueue(commandAt(1))
    await queue.enqueue(commandAt(2))
    stubEnv(true)
    await queue.flush()

    expect(send).toHaveBeenCalledTimes(1)
    expect((send.mock.calls[0]?.[0] as QueuedPunch).commandId).toBe(commandAt(1).commandId)
    expect(queue.pendingCount.value).toBe(2)

    await queue.flush()

    expect(send).toHaveBeenCalledTimes(3)
    const ids = send.mock.calls.map(call => (call[0] as QueuedPunch).commandId)
    expect(ids).toEqual([
      commandAt(1).commandId,
      commandAt(1).commandId,
      commandAt(2).commandId,
    ])
    expect(queue.pendingCount.value).toBe(0)
  })

  it('does not send while offline', async () => {
    stubEnv(false)
    const send = vi.fn().mockResolvedValue(undefined)
    const queue = useOfflineQueue({ dbName: dbName(), send })

    await queue.enqueue(commandAt(1))
    await queue.flush()

    expect(send).not.toHaveBeenCalled()
    expect(queue.pendingCount.value).toBe(1)
  })

  it('flushes pending items on load when starting online', async () => {
    stubEnv(false)
    const name = dbName()
    const offlineQueue = useOfflineQueue({ dbName: name, send: vi.fn().mockResolvedValue(undefined) })
    await offlineQueue.enqueue(commandAt(1))

    stubEnv(true)
    const send = vi.fn().mockResolvedValue(undefined)
    const loadedQueue = useOfflineQueue({ dbName: name, send })
    loadedQueue.start()

    await vi.waitFor(() => {
      expect(send).toHaveBeenCalledTimes(1)
      expect(loadedQueue.pendingCount.value).toBe(0)
    })
    expect((send.mock.calls[0]?.[0] as QueuedPunch).commandId).toBe(commandAt(1).commandId)
    loadedQueue.stop()
  })

  it('default sender posts the queued command with unchanged commandId and photo', async () => {
    stubEnv(true)
    postMock.mockResolvedValue({
      data: { punchId: '01900000-0000-7000-8000-000000000099', status: 'In' },
      error: undefined,
      response: new Response(null, { status: 200 }),
    })
    const queue = useOfflineQueue({ dbName: dbName() })
    const photo = new Blob(['jpeg-bytes'], { type: 'image/jpeg' })
    const command = makeCommand({ commandId: 'default-send-1', reason: 'Hospital', photoBlob: photo })

    await queue.enqueue(command)
    await queue.flush()

    expect(queue.pendingCount.value).toBe(0)
    expect(postMock).toHaveBeenCalledTimes(1)
    expect(postMock.mock.calls[0]?.[0]).toBe('/api/punches')
    const options = postMock.mock.calls[0]?.[1] as {
      body: {
        commandId: string
        ecNumber: string
        kind: string
        reason: string | null
        occurredAt: string
      }
      bodySerializer: () => FormData
    }
    expect(options.body).toMatchObject({
      commandId: 'default-send-1',
      ecNumber: '00312',
      kind: 'clockin',
      reason: 'Hospital',
      occurredAt: '2026-12-19T07:12:00.000Z',
    })
    const form = options.bodySerializer()
    expect(form.get('CommandId')).toBe('default-send-1')
    expect(form.get('EcNumber')).toBe('00312')
    expect(form.get('Kind')).toBe('clockin')
    expect(form.get('Reason')).toBe('Hospital')
    expect(form.get('OccurredAt')).toBe('2026-12-19T07:12:00.000Z')
    expect(form.get('Photo')).toBeInstanceOf(Blob)
    expect((form.get('Photo') as Blob).size).toBe(photo.size)
  })

  it('keeps the record when replay gets a 5xx response and retries it later', async () => {
    stubEnv(false)
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'server_error', message: 'Database unavailable' },
      response: new Response(null, { status: 503 }),
    })
    const queue = useOfflineQueue({ dbName: dbName() })
    await queue.enqueue(commandAt(1))
    stubEnv(true)
    await queue.flush()

    expect(postMock).toHaveBeenCalledTimes(1)
    expect(queue.pendingCount.value).toBe(1)

    postMock.mockResolvedValueOnce({
      data: { punchId: '01900000-0000-7000-8000-000000000099', status: 'In' },
      error: undefined,
      response: new Response(null, { status: 200 }),
    })
    await queue.flush()

    expect(postMock).toHaveBeenCalledTimes(2)
    expect(queue.pendingCount.value).toBe(0)
    const ids = postMock.mock.calls.map(
      call => (call[1] as { body: { commandId: string } }).body.commandId,
    )
    expect(ids).toEqual([commandAt(1).commandId, commandAt(1).commandId])
  })

  it('drops a definite business rejection but reports it and continues with the next item', async () => {
    stubEnv(false)
    const onRejected = vi.fn()
    const queue = useOfflineQueue({ dbName: dbName(), onRejected })
    await queue.enqueue(commandAt(1))
    await queue.enqueue(commandAt(2))
    stubEnv(true)
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'invalid_transition', message: 'Already clocked out.' },
      response: new Response(null, { status: 409 }),
    })
    postMock.mockResolvedValueOnce({
      data: { punchId: '01900000-0000-7000-8000-000000000099', status: 'In' },
      error: undefined,
      response: new Response(null, { status: 200 }),
    })

    await queue.flush()

    expect(postMock).toHaveBeenCalledTimes(2)
    expect(onRejected).toHaveBeenCalledTimes(1)
    expect(onRejected).toHaveBeenCalledWith(
      expect.objectContaining({ commandId: commandAt(1).commandId }),
      'Already clocked out.',
    )
    expect(queue.pendingCount.value).toBe(0)
  })

  it('flushes automatically after enqueue when the browser is online', async () => {
    stubEnv(true)
    const send = vi.fn().mockResolvedValue(undefined)
    const queue = useOfflineQueue({ dbName: dbName(), send })

    await queue.enqueue(commandAt(1))

    await vi.waitFor(() => {
      expect(send).toHaveBeenCalledTimes(1)
      expect(queue.pendingCount.value).toBe(0)
    })
    expect((send.mock.calls[0]?.[0] as QueuedPunch).commandId).toBe(commandAt(1).commandId)
  })

  it('processes items enqueued during an in-flight flush in a later pass', async () => {
    stubEnv(false)
    let releaseFirst = (): void => {}
    const gate = new Promise<void>((resolve) => {
      releaseFirst = resolve
    })
    const send = vi.fn()
    send.mockImplementationOnce(async () => {
      await gate
    })
    send.mockImplementation(async () => {})
    const queue = useOfflineQueue({ dbName: dbName(), send })
    await queue.enqueue(commandAt(1))
    stubEnv(true)

    const firstFlush = queue.flush()
    await vi.waitFor(() => expect(send).toHaveBeenCalledTimes(1))

    const enqueueDuringFlush = queue.enqueue(commandAt(2))
    const secondFlush = queue.flush()
    await enqueueDuringFlush
    releaseFirst()
    await Promise.all([firstFlush, secondFlush])

    await vi.waitFor(() => {
      expect(send).toHaveBeenCalledTimes(2)
      expect(queue.pendingCount.value).toBe(0)
    })
    expect(send.mock.calls.map(call => (call[0] as QueuedPunch).commandId)).toEqual([
      commandAt(1).commandId,
      commandAt(2).commandId,
    ])
  })
})
