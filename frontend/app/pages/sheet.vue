<template>
  <div class="sheet-page min-h-screen bg-kiosk-bg px-4 py-6 text-kiosk-ink antialiased sm:px-6 sm:py-[30px]">
    <div class="mx-auto w-full max-w-[1160px]">
      <AdminHeader active="sheet" class="print-hidden" />

      <div class="mb-[18px] flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 class="text-[22px] font-bold tracking-[-0.02em]">
            Daily attendance register
          </h1>
          <div class="mt-1 text-sm text-kiosk-muted">
            {{ registerSubtitle }}
          </div>
        </div>
        <div class="print-hidden flex flex-wrap items-center gap-2">
          <UInput
            v-model="selectedDate"
            type="date"
            aria-label="Register date"
            :disabled="loading"
            class="w-[170px]"
          />
          <UButton
            label="Print / save PDF"
            color="neutral"
            variant="outline"
            size="sm"
            :disabled="loading || loadError !== null || selectedDate === ''"
            class="cursor-pointer rounded-lg disabled:cursor-not-allowed"
            @click="handlePrint"
          />
        </div>
      </div>

      <UAlert
        v-if="loadError !== null"
        :title="loadError"
        color="error"
        variant="subtle"
        class="print-hidden mb-[18px]"
      />

      <UCard :ui="CARD_UI" class="sheet-card">
        <UTable
          :data="rows"
          :columns="COLUMNS"
          :loading="loading"
          :ui="TABLE_UI"
          empty="No active staff on the register."
        >
          <template #index-cell="{ row }">
            <span class="tabular-nums">{{ row.index + 1 }}</span>
          </template>
          <template #name-cell="{ row }">
            {{ row.original.name }}
          </template>
          <template #ecNumber-cell="{ row }">
            <span class="tabular-nums">{{ row.original.ecNumber }}</span>
          </template>
          <template #position-cell="{ row }">
            {{ row.original.position }}
          </template>
          <template #in-cell="{ row }">
            <span class="tabular-nums">{{ formatTime(row.original.in) }}</span>
          </template>
          <template #errand-cell="{ row }">
            <span class="tabular-nums">{{ formatErrandWindow(row.original) }}</span>
          </template>
          <template #out-cell="{ row }">
            <span class="tabular-nums">{{ formatTime(row.original.out) }}</span>
          </template>
          <template #status-cell="{ row }">
            <UBadge
              :label="toSheetStatusPill(row.original.status).label"
              :color="toSheetStatusPill(row.original.status).color"
              variant="soft"
              size="sm"
              class="rounded-full px-[10px] py-[3px] text-[11.5px] font-semibold"
            />
          </template>
          <template #remarks-cell="{ row }">
            {{ row.original.remarks ?? '' }}
          </template>
          <template #loading>
            <span class="text-[13.5px] text-kiosk-muted">Loading register…</span>
          </template>
        </UTable>

        <div class="mt-5 flex flex-wrap items-center justify-between gap-3">
          <div class="text-[13px] text-kiosk-muted">
            Present {{ summary.present }} · Late {{ summary.late }} · Errand {{ summary.errand }} · Absent {{ summary.absent }}
          </div>
          <div class="text-[13px] text-kiosk-muted">
            Head: ______________ &nbsp; Deputy: ______________
          </div>
        </div>
      </UCard>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import type { components } from '@/lib/types'
import AdminHeader from '@/components/admin/AdminHeader.vue'
import { getApiClient } from '@/lib/api'
import { toSheetStatusPill } from '@/lib/sheet-status'
import { useAuthStore } from '@/stores/auth-store'

type SheetRow = components['schemas']['SheetRow']

interface RegisterSummary {
  present: number
  late: number
  errand: number
  absent: number
}

definePageMeta({ name: 'sheet' })

const CARD_UI = {
  root: 'rounded-[18px] border border-kiosk-line bg-white shadow-[0_1px_2px_rgba(16,24,40,0.05)]',
  body: 'p-6',
}

const TABLE_UI = {
  base: 'w-full border-collapse text-[14px] [&_tbody_tr:last-child_td]:border-b-0',
  thead: '',
  tbody: 'divide-y-0',
  tr: '',
  th: 'border-b border-kiosk-line px-3 py-[11px] text-left text-[11px] font-semibold uppercase tracking-[0.5px] text-kiosk-muted',
  td: 'border-b border-kiosk-line px-3 py-[11px] text-left text-[14px] text-kiosk-ink',
  separator: 'hidden',
  empty: 'px-3 py-8 text-center text-[13.5px] text-kiosk-muted',
  loading: 'px-3 py-8 text-center text-[13.5px] text-kiosk-muted',
}

const COLUMNS = [
  { id: 'index', header: '#' },
  { accessorKey: 'name', header: 'Name' },
  { accessorKey: 'ecNumber', header: 'EC' },
  { accessorKey: 'position', header: 'Position' },
  { accessorKey: 'in', header: 'In' },
  { id: 'errand', accessorFn: (row: SheetRow): string | null => row.errandOut, header: 'Errand' },
  { accessorKey: 'out', header: 'Out' },
  { accessorKey: 'status', header: 'Status' },
  { accessorKey: 'remarks', header: 'Remarks' },
]

const SCHOOL_NAME = 'Mbare High School'
const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"

const toInputDate = (value: Date): string => {
  const year = value.getFullYear()
  const month = String(value.getMonth() + 1).padStart(2, '0')
  const day = String(value.getDate()).padStart(2, '0')
  return `${year}-${month}-${day}`
}

const formatDateLong = (dateValue: string): string => {
  const parsed = new Date(`${dateValue}T00:00:00`)
  if (Number.isNaN(parsed.getTime())) {
    return dateValue
  }
  return parsed.toLocaleDateString('en-GB', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  })
}

const formatTime = (value: string | null): string => {
  if (value === null) {
    return '—'
  }
  const parsed = new Date(value)
  if (Number.isNaN(parsed.getTime())) {
    return '—'
  }
  const hours = String(parsed.getHours()).padStart(2, '0')
  const minutes = String(parsed.getMinutes()).padStart(2, '0')
  return `${hours}:${minutes}`
}

const formatErrandWindow = (row: SheetRow): string => {
  if (row.errandOut === null && row.errandBack === null) {
    return '—'
  }
  if (row.errandOut !== null && row.errandBack !== null) {
    return `${formatTime(row.errandOut)} → ${formatTime(row.errandBack)}`
  }
  if (row.errandOut !== null) {
    return `${formatTime(row.errandOut)} → …`
  }
  return `→ ${formatTime(row.errandBack)}`
}

const auth = useAuthStore()

const selectedDate = ref(toInputDate(new Date()))
const rows = ref<SheetRow[]>([])
const loading = ref(false)
const loadError = ref<string | null>(null)

const registerSubtitle = computed<string>(() =>
  `${SCHOOL_NAME} · ${formatDateLong(selectedDate.value)}`,
)

const summary = computed<RegisterSummary>(() => {
  const counts: RegisterSummary = { present: 0, late: 0, errand: 0, absent: 0 }
  for (const row of rows.value) {
    const status = row.status.trim().toLowerCase()
    if (status === 'not in' || status === 'absent') {
      counts.absent += 1
      continue
    }
    counts.present += 1
    if (status === 'late') {
      counts.late += 1
    }
    if (status === 'on errand' || status === 'errand') {
      counts.errand += 1
    }
  }
  return counts
})

const redirectToLogin = async (): Promise<void> => {
  auth.logout()
  await navigateTo({ path: '/login', query: { redirect: '/sheet' } })
}

const loadSheet = async (): Promise<void> => {
  loading.value = true
  loadError.value = null
  rows.value = []
  try {
    const { data, error, response } = await getApiClient().GET('/api/sheet', {
      params: { query: { date: selectedDate.value } },
    })
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      loadError.value = error?.message ?? "Couldn't load the daily register."
      return
    }
    rows.value = data
  } catch {
    loadError.value = UNREACHABLE_MESSAGE
  } finally {
    loading.value = false
  }
}

const handlePrint = (): void => {
  if (loading.value || loadError.value !== null || selectedDate.value === '') {
    return
  }
  window.print()
}

watch(selectedDate, (nextDate: string): void => {
  if (nextDate === '') {
    rows.value = []
    loadError.value = null
    return
  }
  void loadSheet()
})

onMounted(() => {
  void loadSheet()
})
</script>

<style scoped>
@page {
  margin: 14mm;
}

@media print {
  .sheet-page {
    min-height: auto !important;
    background: #fff !important;
    padding: 0 !important;
  }

  .print-hidden {
    display: none !important;
  }

  .sheet-card {
    border: 1px solid #cbd5e1 !important;
    border-radius: 0 !important;
    box-shadow: none !important;
  }

  :global(body) {
    background: #fff !important;
  }

  :deep(th),
  :deep(td) {
    padding: 6px 8px !important;
    font-size: 11px !important;
  }
}
</style>
