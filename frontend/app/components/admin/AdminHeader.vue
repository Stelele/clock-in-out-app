<template>
  <header class="mb-5 flex flex-wrap items-center justify-between gap-3">
    <div class="flex flex-wrap items-center gap-3">
      <div class="flex items-center gap-[9px] text-sm font-bold">
        <span class="h-[9px] w-[9px] rounded-full bg-kiosk-brand" />
        Clock In
      </div>
      <nav class="flex items-center gap-1 text-[13px] font-medium" aria-label="Admin sections">
        <NuxtLink
          v-for="item in NAV_ITEMS"
          :key="item.key"
          :to="item.path"
          class="rounded-[9px] px-3 py-2"
          :class="item.key === props.active
            ? 'bg-white font-semibold text-kiosk-ink shadow-[0_1px_2px_rgba(16,24,40,0.05)]'
            : 'text-kiosk-muted hover:text-kiosk-ink'"
        >
          {{ item.label }}
        </NuxtLink>
      </nav>
    </div>
    <div class="flex items-center gap-2 text-[13px] text-kiosk-muted">
      <span>Signed in as <b class="text-kiosk-ink">{{ auth.username ?? 'admin' }}</b></span>
      <UButton
        label="Log out"
        color="neutral"
        variant="outline"
        size="xs"
        class="cursor-pointer rounded-lg"
        @click="handleLogout"
      />
    </div>
  </header>
</template>

<script setup lang="ts">
import { useAuthStore } from '@/stores/auth-store'

type AdminSection = 'dashboard' | 'sheet' | 'import'

interface NavItem {
  key: AdminSection
  label: string
  path: string
}

interface Props {
  active: AdminSection
}

const props = defineProps<Props>()

const NAV_ITEMS: NavItem[] = [
  { key: 'dashboard', label: 'Dashboard', path: '/dashboard' },
  { key: 'sheet', label: 'Daily sheet', path: '/sheet' },
  { key: 'import', label: 'Staff import', path: '/import' },
]

const auth = useAuthStore()

const handleLogout = async (): Promise<void> => {
  auth.logout()
  await navigateTo('/login')
}
</script>
