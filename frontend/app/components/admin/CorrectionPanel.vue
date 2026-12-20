<template>
  <UCard :ui="CARD_UI">
    <h2 class="text-[13px] font-semibold uppercase tracking-[0.7px] text-kiosk-muted">
      Corrections
    </h2>
    <p class="mt-1 text-[13px] text-kiosk-muted">
      Record a missed punch for any staff member.
    </p>

    <form class="mt-5 grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3" @submit.prevent="submit">
      <UFormField label="Staff member" name="staff" required class="lg:col-span-2">
        <USelect
          v-model="selectedEc"
          :items="staffOptions"
          value-key="value"
          label-key="label"
          :loading="staffLoading"
          :disabled="submitting"
          placeholder="Select staff member"
          class="w-full"
        />
      </UFormField>

      <UFormField label="Missed punch" name="kind" required>
        <USelect
          v-model="kind"
          :items="KIND_OPTIONS"
          value-key="value"
          label-key="label"
          :disabled="submitting"
          class="w-full"
        />
      </UFormField>

      <UFormField label="Date" name="date" required>
        <UInput
          v-model="date"
          type="date"
          :disabled="submitting"
          class="w-full"
        />
      </UFormField>

      <UFormField label="Intended time" name="intendedTime" required>
        <UInput
          v-model="intendedTime"
          type="time"
          :disabled="submitting"
          class="w-full"
        />
      </UFormField>

      <UFormField label="Reason" name="reason" required class="md:col-span-2 lg:col-span-3">
        <UInput
          v-model="reason"
          placeholder="e.g. Forgot to clock in — arrived at 07:30"
          :disabled="submitting"
          class="w-full"
        />
      </UFormField>

      <div class="flex flex-wrap items-center gap-3 md:col-span-2 lg:col-span-3">
        <UButton
          type="submit"
          label="Record correction"
          :loading="submitting"
          :disabled="staffLoading"
          color="primary"
          variant="solid"
          class="cursor-pointer rounded-xl bg-kiosk-brand px-4 py-2.5 text-[13px] font-semibold text-white hover:bg-[#0c5f58]"
        />
        <p v-if="formError !== null" class="text-[13px] text-kiosk-red" role="alert">
          {{ formError }}
        </p>
      </div>
    </form>

    <p class="mt-4 text-[12px] text-kiosk-faint">
      Recorded alongside the original — never overwritten.
    </p>
  </UCard>
</template>

<script setup lang="ts">
import { onMounted, ref } from 'vue'
import type { components } from '@/lib/types'
import { getApiClient } from '@/lib/api'
import { useAuthStore } from '@/stores/auth-store'

type StaffDto = components['schemas']['StaffDto']

interface StaffOption {
  label: string
  value: string
}

interface KindOption {
  label: string
  value: string
}

const emit = defineEmits<{
  saved: []
}>()

const CARD_UI = {
  root: 'rounded-[18px] border border-kiosk-line bg-white shadow-[0_1px_2px_rgba(16,24,40,0.05)]',
  body: 'p-6',
}

const KIND_OPTIONS: KindOption[] = [
  { label: 'Clock in', value: 'clockin' },
  { label: 'Errand out', value: 'errandout' },
  { label: 'Errand back', value: 'errandback' },
  { label: 'Clock out', value: 'clockout' },
]

const UNREACHABLE_MESSAGE = "Couldn't reach the server — try again"

const toInputDate = (value: Date): string => {
  const year = value.getFullYear()
  const month = String(value.getMonth() + 1).padStart(2, '0')
  const day = String(value.getDate()).padStart(2, '0')
  return `${year}-${month}-${day}`
}

const toIntendedTimeIso = (dateValue: string, timeValue: string): string | null => {
  const normalizedTime = timeValue.length === 5 ? `${timeValue}:00` : timeValue
  const parsed = new Date(`${dateValue}T${normalizedTime}`)
  return Number.isNaN(parsed.getTime()) ? null : parsed.toISOString()
}

const auth = useAuthStore()
const toast = useToast()

const staffOptions = ref<StaffOption[]>([])
const staffLoading = ref(false)
const selectedEc = ref<string | undefined>(undefined)
const kind = ref<string>('clockin')
const date = ref<string>(toInputDate(new Date()))
const intendedTime = ref<string>('')
const reason = ref<string>('')
const submitting = ref(false)
const formError = ref<string | null>(null)

const redirectToLogin = async (): Promise<void> => {
  auth.logout()
  await navigateTo({ path: '/login', query: { redirect: '/dashboard' } })
}

const loadStaff = async (): Promise<void> => {
  staffLoading.value = true
  try {
    const { data, error, response } = await getApiClient().GET('/api/staff')
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      toast.add({ title: 'Could not load the staff list.', color: 'error' })
      return
    }
    staffOptions.value = data
      .filter((member: StaffDto): boolean => member.active)
      .map((member: StaffDto): StaffOption => ({
        label: `${member.name} · ${member.ecNumber} · ${member.position}`,
        value: member.ecNumber,
      }))
  } catch {
    toast.add({ title: UNREACHABLE_MESSAGE, color: 'error' })
  } finally {
    staffLoading.value = false
  }
}

const submit = async (): Promise<void> => {
  if (submitting.value) {
    return
  }
  formError.value = null

  const ecNumber = selectedEc.value
  if (ecNumber === undefined) {
    formError.value = 'Select a staff member.'
    return
  }
  if (date.value === '') {
    formError.value = 'Choose the date of the missed punch.'
    return
  }
  if (intendedTime.value === '') {
    formError.value = 'Enter the intended time.'
    return
  }
  const correctionReason = reason.value.trim()
  if (correctionReason === '') {
    formError.value = 'Enter a reason for the correction.'
    return
  }
  const intendedTimeIso = toIntendedTimeIso(date.value, intendedTime.value)
  if (intendedTimeIso === null) {
    formError.value = 'Enter a valid date and time.'
    return
  }

  submitting.value = true
  try {
    const { data, error, response } = await getApiClient().POST('/api/corrections', {
      body: {
        ecNumber,
        date: date.value,
        kind: kind.value,
        intendedTime: intendedTimeIso,
        reason: correctionReason,
      },
    })
    if (response.status === 401) {
      await redirectToLogin()
      return
    }
    if (error !== undefined || data === undefined) {
      formError.value = error?.message ?? UNREACHABLE_MESSAGE
      return
    }
    const staffName = staffOptions.value
      .find((option: StaffOption): boolean => option.value === ecNumber)
      ?.label.split(' · ')[0] ?? 'staff member'
    toast.add({ title: `Correction recorded for ${staffName}.`, color: 'success' })
    intendedTime.value = ''
    reason.value = ''
    emit('saved')
  } catch {
    formError.value = UNREACHABLE_MESSAGE
  } finally {
    submitting.value = false
  }
}

onMounted(() => {
  void loadStaff()
})
</script>
