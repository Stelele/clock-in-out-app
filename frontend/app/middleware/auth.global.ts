import { useAuthStore } from '@/stores/auth-store'

const PROTECTED_PATHS = new Set(['/dashboard', '/sheet', '/import'])

export default defineNuxtRouteMiddleware((to) => {
  const auth = useAuthStore()

  if (PROTECTED_PATHS.has(to.path) && !auth.isAuthenticated) {
    return navigateTo({ path: '/login', query: { redirect: to.fullPath } })
  }

  if (to.path === '/login' && auth.isAuthenticated) {
    return navigateTo('/dashboard')
  }
})
