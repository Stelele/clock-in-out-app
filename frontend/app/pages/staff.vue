<template>
  <div class="min-h-screen bg-kiosk-bg px-4 py-6 text-kiosk-ink antialiased sm:px-6 sm:py-[30px]">
    <div class="mx-auto w-full max-w-[1160px]">
      <AdminHeader active="staff" />

      <div class="mb-[18px] flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 class="text-[22px] font-bold tracking-[-0.02em]">
            Staff
          </h1>
          <div class="mt-1 text-sm text-kiosk-muted">
            Add, edit or deactivate the people the kiosk recognises.
          </div>
        </div>
        <div class="flex flex-wrap items-center gap-2">
          <UButton
            label="Import staff"
            color="neutral"
            variant="outline"
            class="cursor-pointer rounded-lg"
            @click="goToImport"
          />
          <UButton
            label="Add staff"
            color="primary"
            variant="solid"
            class="cursor-pointer rounded-lg bg-kiosk-brand hover:bg-[#0c5f58]"
            @click="openAdd"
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

      <UCard :ui="CARD_UI">
        <div class="mb-[14px] flex flex-wrap items-center justify-between gap-3">
          <h2 class="text-[13px] font-semibold uppercase tracking-[0.7px] text-kiosk-muted">
            Directory — {{ staff.length }}
          </h2>
          <UInput
            v-model="search"
            placeholder="Search EC, name or position"
            class="w-full max-w-[280px]"
          />
        </div>

        <UTable
          :data="filtered"
          :columns="COLUMNS"
          :loading="loading"
          :ui="TABLE_UI"
          empty="No staff yet. Add someone or import a file."
        >
          <template #status-cell="{ row }">
            <UBadge
              :label="row.original.active ? 'Active' : 'Inactive'"
              :color="row.original.active ? 'success' : 'neutral'"
              variant="soft"
              size="sm"
              class="rounded-full px-[10px] py-[3px] text-[11.5px] font-semibold"
            />
          </template>
          <template #actions-cell="{ row }">
            <div class="flex flex-wrap justify-end gap-2">
              <UButton
                label="Edit"
                color="neutral"
                variant="outline"
                size="xs"
                class="cursor-pointer rounded-lg"
                @click="openEdit(row.original)"
              />
              <UButton
                v-if="row.original.active"
                label="Deactivate"
                color="error"
                variant="outline"
                size="xs"
                class="cursor-pointer rounded-lg"
                @click="askStatusChange(row.original, 'deactivate')"
              />
              <UButton
                v-else
                label="Reactivate"
                color="success"
                variant="outline"
                size="xs"
                class="cursor-pointer rounded-lg"
                @click="askStatusChange(row.original, 'reactivate')"
              />
            </div>
          </template>
        </UTable>
      </UCard>

      <UModal v-model:open="formOpen" :title="editing === null ? 'Add staff' : 'Edit staff'">
        <template #body>
          <div class="flex flex-col gap-4">
            <UFormField label="EC number" name="ecNumber" required>
              <UInput
                v-model="form.ecNumber"
                :disabled="editing !== null"
                placeholder="00312"
                class="w-full"
              />
            </UFormField>
            <UFormField label="Name" name="name" required>
              <UInput v-model="form.name" placeholder="P. Moyo" class="w-full" />
            </UFormField>
            <UFormField label="Position" name="position" required>
              <UInput v-model="form.position" placeholder="Teacher" class="w-full" />
            </UFormField>
            <p class="text-[12px] text-kiosk-muted">
              The EC number is the person's identity and cannot be changed after adding.
            </p>
          </div>
        </template>
        <template #footer>
          <div class="flex w-full justify-end gap-2">
            <UButton
              label="Cancel"
              color="neutral"
              variant="outline"
              class="cursor-pointer rounded-lg"
              @click="formOpen = false"
            />
            <UButton
              :label="editing === null ? 'Add staff' : 'Save changes'"
              color="primary"
              variant="solid"
              :loading="saving"
              class="cursor-pointer rounded-lg bg-kiosk-brand hover:bg-[#0c5f58]"
              @click="save"
            />
          </div>
        </template>
      </UModal>

      <UModal v-model:open="confirmOpen" :title="confirmTitle">
        <template #body>
          <p class="text-[14px] text-kiosk-muted">
            {{ confirmBody }}
          </p>
        </template>
        <template #footer>
          <div class="flex w-full justify-end gap-2">
            <UButton
              label="Cancel"
              color="neutral"
              variant="outline"
              class="cursor-pointer rounded-lg"
              @click="confirmOpen = false"
            />
            <UButton
              :label="pending?.kind === 'deactivate' ? 'Deactivate' : 'Reactivate'"
              :color="pending?.kind === 'deactivate' ? 'error' : 'success'"
              variant="solid"
              :loading="saving"
              class="cursor-pointer rounded-lg"
              @click="confirmStatusChange"
            />
          </div>
        </template>
      </UModal>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import type { components } from '@/lib/types'
import AdminHeader from '@/components/admin/AdminHeader.vue'
import { getApiClient } from '@/lib/api'
import { useAuthStore } from '@/stores/auth-store'

type StaffDto = components['schemas']['StaffDto']

type StatusChange = 'deactivate' | 'reactivate'

interface PendingStatusChange {
  member: StaffDto
  kind: StatusChange
}

definePageMeta({ name: 'staff' })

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
  td: 'border-b border-kiosk-line px-3 py-[11px] align-middle text-left text-[14px] text-kiosk-ink',
  separator: 'hidden',
  empty: 'px-3 py-8 text-center text-[13.5px] text-kiosk-muted',
  loading: 'px-3 py-8 text-center text-[13.5px] text-kiosk-muted',
}

const COLUMNS = [
  { accessorKey: 'ecNumber', header: 'EC' },
  { accessorKey: 'name', header: 'Name' },
  { accessorKey: 'position', header: 'Position' },
  { accessorKey: 'status', header: 'Status' },
  { accessorKey: 'actions', header: '' },
]

const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"

const auth = useAuthStore()

const staff = ref<StaffDto[]>([])
const loading = ref(false)
const saving = ref(false)
const errorMessage = ref<string | null>(null)
const search = ref('')

const formOpen = ref(false)
const editing = ref<StaffDto | null>(null)
const form = reactive({ ecNumber: '', name: '', position: '' })

const confirmOpen = ref(false)
const pending = ref<PendingStatusChange | null>(null)

const filtered = computed<StaffDto[]>(() => {
  const query = search.value.trim().toLowerCase()
  if (query === '') {
    return staff.value
  }
  return staff.value.filter((member: StaffDto): boolean =>
    member.ecNumber.toLowerCase().includes(query)
    || member.name.toLowerCase().includes(query)
    || member.position.toLowerCase().includes(query),
  )
})

const confirmTitle = computed<string>(() =>
  pending.value?.kind === 'deactivate' ? 'Deactivate staff member?' : 'Reactivate staff member?',
)

const confirmBody = computed<string>(() => {
  const member = pending.value?.member
  if (member === undefined) {
    return ''
  }
  return pending.value?.kind === 'deactivate'
    ? `${member.name} (${member.ecNumber}) will stop being recognised at the kiosk. Their punch history is kept.`
    : `${member.name} (${member.ecNumber}) will be recognised at the kiosk again.`
})

const redirectToLogin = async (): Promise<void> => {
  auth.logout()
  await navigateTo({ path: '/login', query: { redirect: '/staff' } })
}

const goToImport = async (): Promise<void> => {
  await navigateTo('/import')
}

const loadStaff = async (): Promise<void> => {
  loading.value = true
  errorMessage.value = null
  try {
    const { data, error, response } = await getApiClient().GET('/api/staff')
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      errorMessage.value = "Couldn't load the staff directory."
      return
    }
    staff.value = data
  } catch {
    errorMessage.value = UNREACHABLE_MESSAGE
  } finally {
    loading.value = false
  }
}

const resetForm = (): void => {
  form.ecNumber = ''
  form.name = ''
  form.position = ''
}

const openAdd = (): void => {
  editing.value = null
  resetForm()
  formOpen.value = true
}

const openEdit = (member: StaffDto): void => {
  editing.value = member
  form.ecNumber = member.ecNumber
  form.name = member.name
  form.position = member.position
  formOpen.value = true
}

const save = async (): Promise<void> => {
  if (saving.value) {
    return
  }
  saving.value = true
  errorMessage.value = null
  try {
    const client = getApiClient()
    if (editing.value === null) {
      const { error, response } = await client.POST('/api/staff', {
        body: { ecNumber: form.ecNumber, name: form.name, position: form.position },
      })
      if (response.status === 401) {
        await redirectToLogin()
        return
      }
      if (error !== undefined) {
        errorMessage.value = error.message
        return
      }
    } else {
      const { error, response } = await client.PUT('/api/staff/{ecNumber}', {
        params: { path: { ecNumber: editing.value.ecNumber } },
        body: { name: form.name, position: form.position },
      })
      if (response.status === 401) {
        await redirectToLogin()
        return
      }
      if (error !== undefined) {
        errorMessage.value = error.message
        return
      }
    }
    formOpen.value = false
    await loadStaff()
  } catch {
    errorMessage.value = UNREACHABLE_MESSAGE
  } finally {
    saving.value = false
  }
}

const askStatusChange = (member: StaffDto, kind: StatusChange): void => {
  pending.value = { member, kind }
  confirmOpen.value = true
}

const confirmStatusChange = async (): Promise<void> => {
  const action = pending.value
  if (action === null || saving.value) {
    return
  }
  saving.value = true
  errorMessage.value = null
  try {
    const client = getApiClient()
    const { error, response } = action.kind === 'deactivate'
      ? await client.POST('/api/staff/{ecNumber}/deactivate', {
        params: { path: { ecNumber: action.member.ecNumber } },
      })
      : await client.POST('/api/staff/{ecNumber}/reactivate', {
        params: { path: { ecNumber: action.member.ecNumber } },
      })
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined) {
      errorMessage.value = error.message
      return
    }
    confirmOpen.value = false
    await loadStaff()
  } catch {
    errorMessage.value = UNREACHABLE_MESSAGE
  } finally {
    saving.value = false
  }
}

onMounted(() => {
  void loadStaff()
})
</script>
