<template>
  <div class="overflow-x-auto">
    <table class="w-full border-collapse text-[14px]">
      <thead>
        <tr>
          <th
            v-for="heading in COLUMNS"
            :key="heading"
            class="border-b border-kiosk-line px-3 py-[11px] text-left text-[11px] font-semibold uppercase tracking-[0.5px] text-kiosk-muted"
          >
            {{ heading }}
          </th>
        </tr>
      </thead>
      <tbody>
        <tr v-if="loading && staff.length === 0">
          <td colspan="6" class="px-3 py-8 text-center text-[13.5px] text-kiosk-muted">
            Loading attendance…
          </td>
        </tr>
        <tr v-else-if="staff.length === 0">
          <td colspan="6" class="px-3 py-8 text-center text-[13.5px] text-kiosk-muted">
            No active staff on the register.
          </td>
        </tr>
        <template v-else>
          <tr
            v-for="row in staff"
            :key="row.ecNumber"
            class="border-b border-kiosk-line last:border-b-0"
          >
            <td class="px-3 py-[11px]">
              <span class="font-bold">{{ row.name }}</span>
            </td>
            <td class="px-3 py-[11px] tabular-nums">
              {{ row.ecNumber }}
            </td>
            <td class="px-3 py-[11px]">
              {{ row.position }}
            </td>
            <td class="px-3 py-[11px] tabular-nums">
              {{ formatTime(row.in) }}
            </td>
            <td class="px-3 py-[11px] tabular-nums">
              {{ formatErrandWindow(row) }}
            </td>
            <td class="px-3 py-[11px]">
              <UBadge
                :label="toBoardStatusPill(row.status).label"
                :color="toBoardStatusPill(row.status).color"
                variant="soft"
                size="sm"
                class="rounded-full px-[10px] py-[3px] text-[11.5px] font-semibold"
              />
            </td>
          </tr>
        </template>
      </tbody>
    </table>
  </div>
</template>

<script setup lang="ts">
import type { components } from '@/lib/types'
import { toBoardStatusPill } from '@/lib/board-status'

type DashboardStaffRow = components['schemas']['DashboardStaffRow']

interface Props {
  staff: DashboardStaffRow[]
  loading?: boolean
}

withDefaults(defineProps<Props>(), {
  loading: false,
})

const COLUMNS = ['Name', 'EC', 'Position', 'In', 'Errand', 'Status']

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

const formatErrandWindow = (row: DashboardStaffRow): string => {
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
</script>
