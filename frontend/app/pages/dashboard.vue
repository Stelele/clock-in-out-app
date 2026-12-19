<template>
  <div class="min-h-screen bg-kiosk-bg px-4 py-6 text-kiosk-ink antialiased sm:px-6 sm:py-[30px]">
    <div class="mx-auto w-full max-w-[1160px]">
      <header class="mb-5 flex flex-wrap items-center justify-between gap-3">
        <div class="flex flex-wrap items-center gap-3">
          <div class="flex items-center gap-[9px] text-sm font-bold">
            <span class="h-[9px] w-[9px] rounded-full bg-kiosk-brand" />
            Clock In
          </div>
          <nav class="flex items-center gap-1 text-[13px] font-medium" aria-label="Admin sections">
            <span class="rounded-[9px] bg-white px-3 py-2 font-semibold text-kiosk-ink shadow-[0_1px_2px_rgba(16,24,40,0.05)]">
              Dashboard
            </span>
            <NuxtLink
              to="/sheet"
              class="rounded-[9px] px-3 py-2 text-kiosk-muted hover:text-kiosk-ink"
            >
              Daily sheet
            </NuxtLink>
            <NuxtLink
              to="/import"
              class="rounded-[9px] px-3 py-2 text-kiosk-muted hover:text-kiosk-ink"
            >
              Staff import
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

      <div class="mb-[18px] flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 class="text-[22px] font-bold tracking-[-0.02em]">
            Today's attendance
          </h1>
          <div class="mt-1 text-sm text-kiosk-muted">
            {{ dateText }}
          </div>
        </div>
        <div class="flex items-center gap-2">
          <UBadge
            :label="syncLabel"
            color="neutral"
            variant="soft"
            size="md"
            class="rounded-full px-[10px] py-1 text-[12px] font-medium"
          />
          <UButton
            label="Refresh"
            color="neutral"
            variant="outline"
            size="sm"
            :loading="loading"
            class="cursor-pointer rounded-lg"
            @click="loadDashboard"
          />
        </div>
      </div>

      <UAlert
        v-if="loadError !== null"
        :title="loadError"
        color="error"
        variant="subtle"
        class="mb-[18px]"
      />

      <div class="mb-[18px] grid grid-cols-1 gap-[18px] sm:grid-cols-2 lg:grid-cols-4">
        <UCard v-for="kpi in kpis" :key="kpi.label" :ui="KPI_CARD_UI">
          <div class="text-[30px] font-extrabold tabular-nums" :class="kpi.colorClass">
            {{ kpi.value }}
          </div>
          <div class="mt-[3px] text-[12.5px] text-kiosk-muted">
            {{ kpi.label }}
          </div>
        </UCard>
      </div>

      <UCard :ui="CARD_UI" class="mb-[18px]">
        <h2 class="mb-[14px] text-[13px] font-semibold uppercase tracking-[0.7px] text-kiosk-muted">
          Staff — live board
        </h2>
        <BoardTable :staff="dashboard?.staff ?? []" :loading="loading" />
      </UCard>

      <CorrectionPanel @saved="handleCorrectionSaved" />
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import type { components } from '@/lib/types'
import BoardTable from '@/components/admin/BoardTable.vue'
import CorrectionPanel from '@/components/admin/CorrectionPanel.vue'
import { getApiClient } from '@/lib/api'
import { useAuthStore } from '@/stores/auth-store'

type DashboardTodayResponse = components['schemas']['DashboardTodayResponse']

interface KpiCard {
  label: string
  value: string
  colorClass: string
}

definePageMeta({ name: 'dashboard' })

const CARD_UI = {
  root: 'rounded-[18px] border border-kiosk-line bg-white shadow-[0_1px_2px_rgba(16,24,40,0.05)]',
  body: 'p-6',
}

const KPI_CARD_UI = {
  root: 'rounded-[16px] border border-kiosk-line bg-white shadow-[0_1px_2px_rgba(16,24,40,0.05)]',
  body: 'p-[18px]',
}

const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"

const formatCount = (value: number | string | undefined): string =>
  value === undefined ? '—' : String(value)

const formatClock = (value: Date): string => {
  const hours = String(value.getHours()).padStart(2, '0')
  const minutes = String(value.getMinutes()).padStart(2, '0')
  return `${hours}:${minutes}`
}

const auth = useAuthStore()

const dashboard = ref<DashboardTodayResponse | null>(null)
const loading = ref(false)
const loadError = ref<string | null>(null)
const lastSynced = ref<Date | null>(null)

const dateText = new Date().toLocaleDateString('en-GB', {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
})

const kpis = computed<KpiCard[]>(() => {
  const data = dashboard.value
  return [
    { label: 'Present', value: formatCount(data?.present), colorClass: 'text-kiosk-success' },
    { label: 'Late', value: formatCount(data?.late), colorClass: 'text-kiosk-amber' },
    { label: 'On errand', value: formatCount(data?.errand), colorClass: 'text-kiosk-blue' },
    { label: 'Not in', value: formatCount(data?.notIn), colorClass: 'text-kiosk-muted' },
  ]
})

const syncLabel = computed<string>(() => {
  if (loading.value) {
    return 'Syncing…'
  }
  if (lastSynced.value === null) {
    return 'Not synced'
  }
  return `Synced ${formatClock(lastSynced.value)}`
})

const loadDashboard = async (): Promise<void> => {
  loading.value = true
  loadError.value = null
  try {
    const { data, error, response } = await getApiClient().GET('/api/dashboard/today')
    if (response.status === 401) {
      auth.logout()
      await navigateTo({ path: '/login', query: { redirect: '/dashboard' } })
      return
    }
    if (error !== undefined || data === undefined) {
      loadError.value = "Couldn't load today's attendance."
      return
    }
    dashboard.value = data
    lastSynced.value = new Date()
  } catch {
    loadError.value = UNREACHABLE_MESSAGE
  } finally {
    loading.value = false
  }
}

const handleCorrectionSaved = async (): Promise<void> => {
  await loadDashboard()
}

const handleLogout = async (): Promise<void> => {
  auth.logout()
  await navigateTo('/login')
}

onMounted(() => {
  void loadDashboard()
})
</script>
