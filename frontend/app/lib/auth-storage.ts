export interface AuthSession {
  token: string
  username: string
  role: string
}

export const AUTH_STORAGE_KEY = 'clock-in.auth'

const isAuthSession = (value: unknown): value is AuthSession => {
  if (typeof value !== 'object' || value === null) {
    return false
  }
  const record = value as Record<string, unknown>
  return (
    typeof record.token === 'string'
    && typeof record.username === 'string'
    && typeof record.role === 'string'
  )
}

export const readAuthSession = (): AuthSession | null => {
  if (typeof localStorage === 'undefined') {
    return null
  }
  try {
    const raw = localStorage.getItem(AUTH_STORAGE_KEY)
    if (raw === null) {
      return null
    }
    const parsed: unknown = JSON.parse(raw)
    return isAuthSession(parsed) ? parsed : null
  } catch {
    return null
  }
}

export const readAuthToken = (): string | null => readAuthSession()?.token ?? null

export const writeAuthSession = (session: AuthSession): void => {
  if (typeof localStorage === 'undefined') {
    return
  }
  try {
    localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(session))
  } catch {
    // Storage can be unavailable (e.g. quota); the in-memory session still works.
  }
}

export const clearAuthSession = (): void => {
  if (typeof localStorage === 'undefined') {
    return
  }
  try {
    localStorage.removeItem(AUTH_STORAGE_KEY)
  } catch {
    // Nothing else to clear when storage is unavailable.
  }
}
