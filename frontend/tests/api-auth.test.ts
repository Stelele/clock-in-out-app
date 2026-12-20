import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AUTH_STORAGE_KEY } from '@/lib/auth-storage'
import { createFakeStorage } from './helpers/storage'

describe('api client auth header', () => {
  let storage: Storage
  let fetchMock: ReturnType<typeof vi.fn<(input: Request) => Promise<Response>>>

  beforeEach(() => {
    vi.resetModules()
    storage = createFakeStorage()
    vi.stubGlobal('localStorage', storage)
    vi.stubGlobal('useRuntimeConfig', () => ({
      public: { apiBaseUrl: 'http://api.test' },
    }))
    fetchMock = vi.fn(async (): Promise<Response> =>
      new Response(JSON.stringify([]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )
    vi.stubGlobal('fetch', fetchMock)
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('attaches the stored bearer token to requests', async () => {
    storage.setItem(AUTH_STORAGE_KEY, JSON.stringify({
      token: 'jwt-123',
      username: 'head',
      role: 'admin',
    }))
    const { getApiClient } = await import('@/lib/api')

    const { response } = await getApiClient().GET('/api/staff')

    expect(response.status).toBe(200)
    const request = fetchMock.mock.calls[0]?.[0]
    expect(request?.headers.get('Authorization')).toBe('Bearer jwt-123')
  })

  it('sends no Authorization header when signed out', async () => {
    const { getApiClient } = await import('@/lib/api')

    await getApiClient().GET('/api/staff')

    const request = fetchMock.mock.calls[0]?.[0]
    expect(request?.headers.get('Authorization')).toBeNull()
  })
})
