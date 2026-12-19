import { computed, ref } from 'vue'
import { defineStore } from 'pinia'
import type { AuthSession } from '@/lib/auth-storage'
import { clearAuthSession, readAuthSession, writeAuthSession } from '@/lib/auth-storage'
import { getApiClient } from '@/lib/api'

const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"

export const useAuthStore = defineStore('auth', () => {
  const session = ref<AuthSession | null>(readAuthSession())

  const token = computed<string | null>(() => session.value?.token ?? null)
  const username = computed<string | null>(() => session.value?.username ?? null)
  const role = computed<string | null>(() => session.value?.role ?? null)
  const isAuthenticated = computed<boolean>(() => session.value !== null)

  const login = async (usernameInput: string, password: string): Promise<string | null> => {
    try {
      const { data, error } = await getApiClient().POST('/api/auth/login', {
        body: {
          username: usernameInput,
          password,
        },
      })

      if (error !== undefined || data === undefined) {
        return error?.message ?? 'Invalid username or password.'
      }

      const nextSession: AuthSession = {
        token: data.token,
        username: data.username,
        role: data.role,
      }
      session.value = nextSession
      writeAuthSession(nextSession)
      return null
    } catch {
      return UNREACHABLE_MESSAGE
    }
  }

  const logout = (): void => {
    session.value = null
    clearAuthSession()
  }

  return {
    token,
    username,
    role,
    isAuthenticated,
    login,
    logout,
  }
})
