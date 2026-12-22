<template>
  <div class="min-h-screen bg-kiosk-bg px-4 py-6 text-kiosk-ink antialiased sm:px-6 sm:py-[30px]">
    <div class="mx-auto w-full max-w-[1160px]">
      <AdminHeader active="staff" />

      <div class="mb-[18px] flex flex-wrap items-start justify-between gap-3">
        <div>
          <UButton
            label="← Back to staff"
            color="neutral"
            variant="ghost"
            size="xs"
            class="-ml-2 mb-1 cursor-pointer rounded-lg"
            @click="goToStaff"
          />
          <h1 class="text-[22px] font-bold tracking-[-0.02em]">
            Import staff
          </h1>
          <div class="mt-1 text-sm text-kiosk-muted">
            Upload your EC register as Excel (.xlsx) or CSV.
          </div>
        </div>
        <div class="flex flex-wrap items-center gap-2">
          <UButton
            label="Download template"
            color="neutral"
            variant="outline"
            class="cursor-pointer rounded-lg"
            @click="downloadTemplate"
          />
          <UButton
            label="Download all staff"
            color="neutral"
            variant="outline"
            :loading="exporting"
            class="cursor-pointer rounded-lg"
            @click="downloadAllStaff"
          />
        </div>
      </div>

      <UAlert
        v-if="errorMessage !== null"
        :title="errorMessage"
        color="error"
        variant="subtle"
        class="mb-[18px]"
      />

      <UAlert
        v-if="confirmResult !== null"
        :title="successTitle"
        :description="confirmCount > 0
          ? 'Each person was registered in the staff directory.'
          : 'No rows were ready to import.'"
        :color="confirmCount > 0 ? 'success' : 'neutral'"
        variant="subtle"
        class="mb-[18px]"
      />

      <UCard :ui="CARD_UI" class="mb-[18px]">
        <UFileUpload
          v-model="selectedFile"
          accept=".xlsx,.csv"
          :disabled="parsing || confirming"
          :preview="false"
          :ui="UPLOAD_UI"
        >
          <div class="flex flex-col items-center">
            <div class="text-[15px] font-semibold text-kiosk-ink">
              Drag &amp; drop your register here, or <span class="font-bold text-kiosk-brand">browse</span>
            </div>
            <div class="mt-[6px] text-[13px] text-kiosk-muted">
              EC number · Name · Position
            </div>
            <div class="mt-[14px] flex justify-center gap-2">
              <span
                v-for="extension in EXTENSIONS"
                :key="extension"
                class="rounded-lg border border-kiosk-line bg-white px-[10px] py-1 text-[12px] font-semibold text-kiosk-muted"
              >
                {{ extension }}
              </span>
            </div>
            <div
              v-if="selectedFile !== null && !parsing"
              class="mt-3 text-[12.5px] text-kiosk-muted"
            >
              Selected: <b class="text-kiosk-ink">{{ selectedFile.name }}</b>
            </div>
          </div>
        </UFileUpload>
        <p
          v-if="parsing"
          class="mt-3 text-center text-[13px] text-kiosk-muted"
          role="status"
        >
          Reading the register…
        </p>
      </UCard>

      <UCard v-if="previewRows.length > 0 || parsing" :ui="CARD_UI">
        <h2 class="mb-[14px] text-[13px] font-semibold uppercase tracking-[0.7px] text-kiosk-muted">
          Preview — {{ previewRows.length }} rows
        </h2>
        <UTable
          :data="previewRows"
          :columns="COLUMNS"
          :loading="parsing"
          :ui="TABLE_UI"
          :meta="TABLE_META"
          empty="No rows found in the file."
        >
          <template #ecNumber-cell="{ row }">
            <span class="tabular-nums">{{ displayCell(row.original.ecNumber) }}</span>
          </template>
          <template #name-cell="{ row }">
            {{ displayCell(row.original.name) }}
          </template>
          <template #position-cell="{ row }">
            {{ displayCell(row.original.position) }}
          </template>
          <template #status-cell="{ row }">
            <div class="flex flex-col items-start gap-1 whitespace-normal">
              <UBadge
                :label="toImportStatusBadge(row.original.status).label"
                :color="toImportStatusBadge(row.original.status).color"
                variant="soft"
                size="sm"
                class="rounded-full px-[10px] py-[3px] text-[11.5px] font-semibold"
              />
              <span
                v-if="row.original.warning"
                class="max-w-[360px] text-[12px] text-kiosk-amber"
              >
                {{ row.original.warning }}
              </span>
            </div>
          </template>
          <template #loading>
            <span class="text-[13.5px] text-kiosk-muted">Reading the register…</span>
          </template>
        </UTable>

        <div class="mt-[16px] flex flex-wrap items-center gap-3">
          <UButton
            :label="confirmButtonLabel"
            :loading="confirming"
            :disabled="!canConfirm"
            color="primary"
            variant="solid"
            class="cursor-pointer rounded-xl bg-kiosk-brand px-4 py-2.5 text-[13px] font-semibold text-white hover:bg-[#0c5f58] disabled:cursor-not-allowed disabled:opacity-65"
            @click="handleConfirm"
          />
          <UButton
            v-if="confirmResult !== null"
            label="Import another file"
            color="neutral"
            variant="outline"
            class="cursor-pointer rounded-xl"
            @click="resetImport"
          />
          <span class="text-[12px] text-kiosk-faint">
            Emits a StaffRegistered event per person (source of truth).
          </span>
        </div>
      </UCard>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { components } from '@/lib/types'
import AdminHeader from '@/components/admin/AdminHeader.vue'
import { getApiClient } from '@/lib/api'
import { downloadCsv, staffExportRows, staffTemplateRows } from '@/lib/csv'
import { toImportStatusBadge } from '@/lib/import-status'
import { useAuthStore } from '@/stores/auth-store'

type StaffImportRow = components['schemas']['StaffImportRow']
type ConfirmImportResponse = components['schemas']['ConfirmImportResponse']

definePageMeta({ name: 'import' })

const CARD_UI = {
  root: 'rounded-[18px] border border-kiosk-line bg-white shadow-[0_1px_2px_rgba(16,24,40,0.05)]',
  body: 'p-6',
}

const UPLOAD_UI = {
  root: 'w-full',
  base: 'w-full cursor-pointer rounded-[18px] border-2 border-dashed border-kiosk-line bg-[#fafbfc] px-[30px] py-10 text-center transition-colors hover:border-kiosk-brand data-[dragging=true]:border-kiosk-brand data-[dragging=true]:bg-kiosk-brand-soft',
  wrapper: 'flex flex-col items-center justify-center text-center',
}

const TABLE_UI = {
  base: 'w-full border-collapse text-[14px] [&_tbody_tr:last-child_td]:border-b-0',
  thead: '',
  tbody: 'divide-y-0',
  tr: '',
  th: 'border-b border-kiosk-line px-3 py-[11px] text-left text-[11px] font-semibold uppercase tracking-[0.5px] text-kiosk-muted',
  td: 'border-b border-kiosk-line px-3 py-[11px] align-top text-left text-[14px] text-kiosk-ink',
  separator: 'hidden',
  empty: 'px-3 py-8 text-center text-[13.5px] text-kiosk-muted',
  loading: 'px-3 py-8 text-center text-[13.5px] text-kiosk-muted',
}

const TABLE_META = {
  class: {
    tr: (row: { original: StaffImportRow }): string => {
      const status = row.original.status.trim().toLowerCase()
      if (status === 'missing-columns') {
        return 'bg-kiosk-red-soft/60'
      }
      if (status === 'duplicate' || status === 'needs-review') {
        return 'bg-kiosk-amber-soft/60'
      }
      return ''
    },
  },
}

const COLUMNS = [
  { accessorKey: 'ecNumber', header: 'EC' },
  { accessorKey: 'name', header: 'Name' },
  { accessorKey: 'position', header: 'Position' },
  { accessorKey: 'status', header: 'Status' },
]

const EXTENSIONS = ['.xlsx', '.csv']
const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"

const displayCell = (value: string | null | undefined): string =>
  value === null || value === undefined || value.trim() === '' ? '—' : value

const auth = useAuthStore()
const toast = useToast()

const selectedFile = ref<File | null>(null)
const previewRows = ref<StaffImportRow[]>([])
const parsing = ref(false)
const confirming = ref(false)
const exporting = ref(false)
const errorMessage = ref<string | null>(null)
const confirmResult = ref<ConfirmImportResponse | null>(null)

const readyCount = computed<number>(() =>
  previewRows.value.filter((row: StaffImportRow): boolean =>
    row.status.trim().toLowerCase() === 'ready',
  ).length,
)

const confirmCount = computed<number>(() => {
  if (confirmResult.value === null) {
    return readyCount.value
  }
  return Number(confirmResult.value.imported)
})

const successTitle = computed<string>(() => {
  const count = confirmCount.value
  return count === 1 ? '1 staff member imported' : `${count} staff imported`
})

const confirmButtonLabel = computed<string>(() => {
  if (confirmResult.value !== null) {
    return `✓ Imported ${confirmCount.value} staff`
  }
  return `Import ${readyCount.value} staff`
})

const canConfirm = computed<boolean>(() =>
  readyCount.value > 0
  && confirmResult.value === null
  && !confirming.value
  && !parsing.value,
)

const redirectToLogin = async (): Promise<void> => {
  auth.logout()
  await navigateTo({ path: '/login', query: { redirect: '/import' } })
}

const goToStaff = async (): Promise<void> => {
  await navigateTo('/staff')
}

const downloadTemplate = (): void => {
  downloadCsv('staff-import-template.csv', staffTemplateRows())
}

const downloadAllStaff = async (): Promise<void> => {
  exporting.value = true
  errorMessage.value = null
  try {
    const { data, error, response } = await getApiClient().GET('/api/staff')
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      errorMessage.value = "Couldn't download the staff list."
      return
    }
    const today = new Date().toISOString().slice(0, 10)
    downloadCsv(`staff-${today}.csv`, staffExportRows(data))
  } catch {
    errorMessage.value = UNREACHABLE_MESSAGE
  } finally {
    exporting.value = false
  }
}

const parseFile = async (file: File): Promise<void> => {
  parsing.value = true
  errorMessage.value = null
  confirmResult.value = null
  previewRows.value = []
  try {
    const form = new FormData()
    form.append('file', file)
    const { data, error, response } = await getApiClient().POST('/api/staff/import', {
      body: { file: file.name },
      bodySerializer: () => form,
    })
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      errorMessage.value = error?.message ?? "Couldn't read the file — try again."
      return
    }
    if (data.length === 0) {
      errorMessage.value = 'No staff rows were found in that file.'
      return
    }
    previewRows.value = data
  } catch {
    errorMessage.value = UNREACHABLE_MESSAGE
  } finally {
    parsing.value = false
  }
}

const handleConfirm = async (): Promise<void> => {
  if (!canConfirm.value) {
    return
  }
  confirming.value = true
  errorMessage.value = null
  try {
    const { data, error, response } = await getApiClient().POST('/api/staff/import/confirm', {
      body: { rows: previewRows.value },
    })
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      errorMessage.value = error?.message ?? "Couldn't import the staff — try again."
      return
    }
    confirmResult.value = data
    const imported = Number(data.imported)
    toast.add({
      title: imported === 1 ? '1 staff member imported' : `${imported} staff imported`,
      color: imported > 0 ? 'success' : 'neutral',
    })
  } catch {
    errorMessage.value = UNREACHABLE_MESSAGE
  } finally {
    confirming.value = false
  }
}

const resetImport = (): void => {
  selectedFile.value = null
  previewRows.value = []
  confirmResult.value = null
  errorMessage.value = null
}

watch(selectedFile, (file: File | null): void => {
  if (file !== null) {
    void parseFile(file)
  }
})
</script>
