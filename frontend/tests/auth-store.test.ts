import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AUTH_STORAGE_KEY } from '@/lib/auth-storage'
import { useAuthStore } from '@/stores/auth-store'
import { createFakeStorage } from './helpers/storage'

const mocks = vi.hoisted(() => ({
  getApiClient: vi.fn(),
}))

vi.mock('@/lib/api', () => ({
  getApiClient: mocks.getApiClient,
}))

describe('useAuthStore', () => {
  let postMock: ReturnType<typeof vi.fn>

  beforeEach(() => {
    vi.stubGlobal('localStorage', createFakeStorage())
    setActivePinia(createPinia())
    postMock = vi.fn()
    mocks.getApiClient.mockReset()
    mocks.getApiClient.mockReturnValue({ POST: postMock })
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('logs in and persists the token session', async () => {
    postMock.mockResolvedValueOnce({
      data: { token: 'jwt-head-123', username: 'head', role: 'admin' },
      error: undefined,
      response: new Response(null, { status: 200 }),
    })

    const auth = useAuthStore()
    expect(auth.isAuthenticated).toBe(false)

    const loginError = await auth.login('head', 'head-pilot-2026')

    expect(loginError).toBeNull()
    expect(auth.isAuthenticated).toBe(true)
    expect(auth.token).toBe('jwt-head-123')
    expect(auth.username).toBe('head')
    expect(auth.role).toBe('admin')
    expect(postMock).toHaveBeenCalledWith('/api/auth/login', {
      body: { username: 'head', password: 'head-pilot-2026' },
    })
    expect(JSON.parse(localStorage.getItem(AUTH_STORAGE_KEY) ?? 'null')).toEqual({
      token: 'jwt-head-123',
      username: 'head',
      role: 'admin',
    })
  })

  it('returns the server message and stays signed out on bad credentials', async () => {
    postMock.mockResolvedValueOnce({
      data: undefined,
      error: { code: 'invalid_credentials', message: 'Invalid username or password.' },
      response: new Response(null, { status: 401 }),
    })

    const auth = useAuthStore()
    const loginError = await auth.login('head', 'wrong')

    expect(loginError).toBe('Invalid username or password.')
    expect(auth.isAuthenticated).toBe(false)
    expect(auth.token).toBeNull()
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull()
  })

  it('returns an unreachable message when the request throws', async () => {
    postMock.mockRejectedValueOnce(new TypeError('fetch failed'))

    const auth = useAuthStore()
    const loginError = await auth.login('head', 'head-pilot-2026')

    expect(loginError).toBe("Couldn't reach the server — try again")
    expect(auth.isAuthenticated).toBe(false)
  })

  it('restores a persisted session and clears it on logout', async () => {
    localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify({
      token: 'jwt-deputy-456',
      username: 'deputy',
      role: 'admin',
    }))

    const auth = useAuthStore()

    expect(auth.isAuthenticated).toBe(true)
    expect(auth.token).toBe('jwt-deputy-456')
    expect(auth.username).toBe('deputy')

    auth.logout()

    expect(auth.isAuthenticated).toBe(false)
    expect(auth.token).toBeNull()
    expect(auth.username).toBeNull()
    expect(auth.role).toBeNull()
    expect(localStorage.getItem(AUTH_STORAGE_KEY)).toBeNull()
  })
})
