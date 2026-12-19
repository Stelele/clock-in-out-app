<template>
  <div class="min-h-screen bg-kiosk-bg text-kiosk-ink antialiased">
    <div class="flex min-h-screen items-start justify-center px-4 py-6 sm:px-6 sm:py-[30px]">
      <div class="w-full max-w-[880px] rounded-[28px] bg-kiosk-device p-2 shadow-[0_24px_60px_rgba(16,24,40,0.16)] sm:p-3">
        <div class="relative flex min-h-[520px] flex-col overflow-hidden rounded-[20px] bg-kiosk-surface">
          <header class="flex items-center gap-[14px] border-b border-kiosk-line px-[22px] py-4">
            <div class="flex items-center gap-[9px] text-sm font-bold">
              <span class="h-[9px] w-[9px] rounded-full bg-kiosk-brand" />
              Clock In
            </div>
            <div class="text-[12.5px] text-kiosk-muted">
              {{ SCHOOL_NAME }}
            </div>
            <div class="flex-1" />
            <span
              class="flex items-center gap-[6px] rounded-full px-[10px] py-1 text-[11px] font-semibold"
              :class="isOnline ? 'bg-kiosk-success-soft text-kiosk-success' : 'bg-kiosk-red-soft text-kiosk-red'"
            >
              <span class="h-[6px] w-[6px] rounded-full bg-current" />
              {{ isOnline ? 'Online' : 'Offline' }}
            </span>
          </header>

          <div class="grid flex-1" :class="isNarrow ? 'grid-cols-1' : 'grid-cols-[1.05fr_1fr]'">
            <section
              v-if="showLeft"
              class="flex flex-col"
              :class="isNarrow
                ? 'items-center border-b border-kiosk-line px-[26px] pb-6 pt-[30px] text-center'
                : 'border-r border-kiosk-line px-[26px] py-6'"
            >
              <div
                class="font-extrabold leading-none tracking-[-0.03em] tabular-nums"
                :class="isNarrow ? 'text-[48px]' : 'text-[34px]'"
              >
                {{ timeText }}
              </div>
              <div class="mt-1 text-[12.5px] font-medium text-kiosk-muted">
                {{ dateText }}
              </div>
              <div class="mt-[22px] text-[17px] font-bold">
                Enter your EC number
              </div>
              <div class="mt-1 text-[12.5px] text-kiosk-muted">
                The system recognises you — nothing else to type.
              </div>
              <div
                class="mt-[14px] min-h-[34px] text-[26px] font-bold tracking-[6px] tabular-nums"
                aria-label="EC number entry"
              >
                <template v-if="ec.length > 0">
                  {{ ec }}<span class="text-kiosk-faint">{{ ecPlaceholder }}</span>
                </template>
                <span v-else class="text-kiosk-faint">·····</span>
              </div>
              <div class="mt-1 min-h-[17px] text-[12.5px] text-kiosk-red" role="alert">
                {{ errorMessage }}
              </div>
              <div class="mt-2 w-full max-w-[320px]" :class="isNarrow ? 'mx-auto' : ''">
                <EcKeypad
                  :disabled="keypadDisabled"
                  @digit="handleDigit"
                  @backspace="backspace"
                  @clear="clear"
                />
              </div>
            </section>

            <section
              v-if="showRight"
              class="flex flex-col items-center justify-center px-7 text-center"
              :class="isNarrow ? 'py-[22px]' : 'py-[26px]'"
            >
              <div v-if="current === null" class="flex w-full flex-col items-center">
                <div class="mb-4 flex h-[62px] w-[62px] items-center justify-center rounded-[18px] bg-kiosk-brand-soft text-kiosk-brand">
                  <svg
                    width="26"
                    height="26"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    stroke-width="2"
                    stroke-linecap="round"
                    stroke-linejoin="round"
                    aria-hidden="true"
                  >
                    <path d="M20 6L9 17l-5-5" />
                  </svg>
                </div>
                <div class="text-[17px] font-bold">
                  Ready
                </div>
                <div class="mt-[6px] text-[13px] text-kiosk-muted">
                  Enter your EC number to begin
                </div>
              </div>

              <div v-else-if="current !== null" class="flex w-full flex-col items-center">
                <UAvatar
                  :text="initials"
                  :ui="{
                    root: 'size-[74px] bg-kiosk-brand-soft',
                    fallback: 'text-[26px] font-bold text-kiosk-brand',
                  }"
                  class="mb-3"
                />
                <div class="text-[20px] font-bold">
                  {{ current.name }}
                </div>
                <div class="mt-[3px] text-[13px] text-kiosk-muted">
                  {{ current.position }} · EC {{ current.ecNumber }}
                </div>

                <template v-if="actionConfig">
                  <div
                    class="mt-[14px] inline-flex items-center gap-[7px] rounded-full px-[13px] py-[6px] text-[13px] font-semibold"
                    :class="statusLineClass"
                  >
                    <span class="h-[7px] w-[7px] rounded-full bg-current" />
                    {{ actionConfig.statusLabel }}
                  </div>

                  <UButton
                    :label="actionConfig.primaryLabel"
                    :loading="state === 'submitting'"
                    :disabled="actionConfig.primaryKind === null"
                    color="primary"
                    variant="solid"
                    block
                    class="mt-6 w-full max-w-[320px] cursor-pointer rounded-2xl border-0 px-[18px] py-[18px] text-[19px] font-bold text-white transition-transform active:scale-[0.98] disabled:cursor-not-allowed disabled:opacity-60"
                    :class="actionConfig.primaryAmber
                      ? 'bg-kiosk-amber-bright shadow-[0_10px_24px_rgba(234,140,18,0.30)] hover:bg-[#d97f0d]'
                      : 'bg-kiosk-brand shadow-[0_10px_24px_rgba(15,118,110,0.32)] hover:bg-[#0c5f58]'"
                    @click="handlePrimary"
                  />

                  <UButton
                    v-if="actionConfig.secondaryLabel"
                    :label="actionConfig.secondaryLabel"
                    :disabled="state === 'submitting'"
                    color="neutral"
                    variant="outline"
                    block
                    class="mt-3 w-full max-w-[320px] cursor-pointer rounded-[14px] border-[1.5px] border-kiosk-line bg-white px-[13px] py-[13px] text-[14.5px] font-semibold text-kiosk-ink hover:border-kiosk-brand hover:text-kiosk-brand"
                    @click="handleSecondary"
                  />

                  <UButton
                    :disabled="state === 'submitting'"
                    color="error"
                    variant="outline"
                    block
                    class="mt-3 flex w-full max-w-[320px] cursor-pointer items-center justify-center gap-2 rounded-[14px] border-[1.5px] border-kiosk-red-line bg-white px-[13px] py-[13px] text-[14.5px] font-bold text-kiosk-red hover:bg-kiosk-red-soft"
                    @click="handleCancel"
                  >
                    <svg
                      width="15"
                      height="15"
                      viewBox="0 0 24 24"
                      fill="none"
                      stroke="currentColor"
                      stroke-width="2.5"
                      stroke-linecap="round"
                      aria-hidden="true"
                    >
                      <path d="M18 6L6 18M6 6l12 12" />
                    </svg>
                    That's not me
                  </UButton>
                </template>
              </div>
            </section>
          </div>

          <PunchResult
            v-if="state === 'success' && success !== null"
            :title="success.title"
            :time="success.time"
            :bye="success.bye"
          />

          <div
            v-if="errandSheetOpen"
            class="absolute inset-x-0 bottom-0 z-10 animate-kiosk-rise rounded-t-[22px] bg-kiosk-surface px-6 pb-[26px] pt-[22px] shadow-[0_-10px_40px_rgba(16,24,40,0.20)]"
          >
            <h3 class="text-[16px] font-bold">
              Reason for errand
            </h3>
            <p class="mb-4 mt-1 text-[13px] text-kiosk-muted">
              Record why you're leaving, then confirm.
            </p>
            <div class="flex flex-wrap gap-[9px]">
              <UButton
                v-for="reason in ERRAND_REASONS"
                :key="reason"
                :label="reason"
                :disabled="state === 'submitting'"
                :aria-pressed="selectedReason === reason"
                color="neutral"
                variant="outline"
                class="cursor-pointer rounded-full px-4 py-[10px] text-[14px] font-semibold"
                :class="selectedReason === reason
                  ? 'border-kiosk-brand bg-kiosk-brand text-white hover:bg-kiosk-brand hover:text-white'
                  : 'border-kiosk-line bg-white text-kiosk-ink hover:border-kiosk-brand hover:text-kiosk-brand'"
                @click="selectedReason = reason"
              />
            </div>
            <div class="mt-5 flex flex-wrap gap-3">
              <UButton
                label="Confirm errand"
                :loading="state === 'submitting'"
                color="primary"
                variant="solid"
                class="min-w-[180px] flex-1 cursor-pointer rounded-[14px] bg-kiosk-brand px-[18px] py-[14px] text-[15px] font-bold text-white hover:bg-[#0c5f58]"
                @click="confirmErrand"
              />
              <UButton
                label="Cancel"
                :disabled="state === 'submitting'"
                color="neutral"
                variant="outline"
                class="cursor-pointer rounded-[14px] border-[1.5px] border-kiosk-line bg-white px-[18px] py-[14px] text-[15px] font-semibold text-kiosk-ink hover:border-kiosk-brand hover:text-kiosk-brand"
                @click="closeErrandSheet"
              />
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { PunchKind, PunchState, StaffStatus } from '@/composables/usePunch'
import EcKeypad from '@/components/kiosk/EcKeypad.vue'
import PunchResult from '@/components/kiosk/PunchResult.vue'
import { usePunch } from '@/composables/usePunch'

definePageMeta({ name: 'kiosk' })

type StatusTone = 'out' | 'in' | 'errand'

interface ActionConfig {
  statusLabel: string
  statusTone: StatusTone
  primaryLabel: string
  primaryKind: PunchKind | null
  primaryAmber: boolean
  secondaryLabel: string | null
}

const SCHOOL_NAME = 'Mbare High School'
const EC_LENGTH = 5
const NARROW_QUERY = '(max-width: 700px), (orientation: portrait)'
const ERRAND_REASONS = ['School business', 'Personal', 'Hospital', 'Social visit', 'Other'] as const

const STATUS_ACTIONS: Record<StaffStatus, ActionConfig> = {
  out: {
    statusLabel: 'Not clocked in yet',
    statusTone: 'out',
    primaryLabel: 'Clock in',
    primaryKind: 'clockin',
    primaryAmber: false,
    secondaryLabel: null,
  },
  in: {
    statusLabel: 'Clocked in',
    statusTone: 'in',
    primaryLabel: 'Clock out',
    primaryKind: 'clockout',
    primaryAmber: true,
    secondaryLabel: 'Start errand',
  },
  errand: {
    statusLabel: 'On errand',
    statusTone: 'errand',
    primaryLabel: 'Back from errand',
    primaryKind: 'errandback',
    primaryAmber: false,
    secondaryLabel: 'Clock out (end day)',
  },
  done: {
    statusLabel: 'Day complete',
    statusTone: 'out',
    primaryLabel: 'Day complete',
    primaryKind: null,
    primaryAmber: false,
    secondaryLabel: null,
  },
}

const toast = useToast()
const {
  state,
  ec,
  current,
  error: errorMessage,
  success,
  typeEc,
  backspace,
  clear,
  punch,
  cancel,
} = usePunch({
  notifyError: (message: string): void => {
    toast.add({ title: message, color: 'error' })
  },
  notifyQueued: (message: string): void => {
    toast.add({ title: message, color: 'info' })
  },
})

const now = ref(new Date())
const isNarrow = ref(false)
const isOnline = ref(true)
const errandSheetOpen = ref(false)
const selectedReason = ref<string>(ERRAND_REASONS[0])

let clockTimer: ReturnType<typeof setInterval> | null = null
let mediaQuery: MediaQueryList | null = null

const timeText = computed<string>(() => {
  const hours = String(now.value.getHours()).padStart(2, '0')
  const minutes = String(now.value.getMinutes()).padStart(2, '0')
  return `${hours}:${minutes}`
})

const dateText = computed<string>(() =>
  now.value.toLocaleDateString('en-GB', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }),
)

const ecPlaceholder = computed<string>(() =>
  '·'.repeat(Math.max(0, EC_LENGTH - ec.value.length)),
)

const initials = computed<string>(() => {
  const name = current.value?.name ?? ''
  return name
    .split(/\s+/)
    .map((word: string) => word.replace(/[^A-Za-z]/g, '').charAt(0))
    .join('')
    .slice(0, 2)
    .toUpperCase()
})

const actionConfig = computed<ActionConfig | null>(() => {
  const staff = current.value
  return staff === null ? null : STATUS_ACTIONS[staff.status]
})

const statusLineClass = computed<string>(() => {
  switch (actionConfig.value?.statusTone) {
    case 'in':
      return 'bg-kiosk-success-soft text-kiosk-success'
    case 'errand':
      return 'bg-kiosk-blue-soft text-kiosk-blue'
    default:
      return 'bg-kiosk-neutral-soft text-kiosk-muted'
  }
})

const keypadDisabled = computed<boolean>(() =>
  state.value === 'looking-up'
  || state.value === 'recognised'
  || state.value === 'submitting'
  || state.value === 'success',
)

const showLeft = computed<boolean>(() =>
  !(isNarrow.value && current.value !== null),
)

const showRight = computed<boolean>(() =>
  !isNarrow.value || current.value !== null,
)

const handleDigit = (digit: string): void => {
  void typeEc(digit)
}

const handlePrimary = (): void => {
  const config = actionConfig.value
  if (config === null || config.primaryKind === null) {
    return
  }
  void punch(config.primaryKind)
}

const handleSecondary = (): void => {
  const staff = current.value
  if (staff === null) {
    return
  }
  if (staff.status === 'errand') {
    void punch('clockout')
    return
  }
  selectedReason.value = ERRAND_REASONS[0]
  errandSheetOpen.value = true
}

const confirmErrand = async (): Promise<void> => {
  await punch('errandout', selectedReason.value)
}

const closeErrandSheet = (): void => {
  if (state.value !== 'submitting') {
    errandSheetOpen.value = false
  }
}

const handleCancel = (): void => {
  cancel()
}

const handleMediaChange = (event: MediaQueryListEvent): void => {
  isNarrow.value = event.matches
}

const updateOnline = (): void => {
  isOnline.value = navigator.onLine
}

watch(state, (value: PunchState): void => {
  if (value === 'success' || value === 'idle') {
    errandSheetOpen.value = false
  }
})

onMounted(() => {
  mediaQuery = window.matchMedia(NARROW_QUERY)
  isNarrow.value = mediaQuery.matches
  mediaQuery.addEventListener('change', handleMediaChange)

  updateOnline()
  window.addEventListener('online', updateOnline)
  window.addEventListener('offline', updateOnline)

  clockTimer = setInterval(() => {
    now.value = new Date()
  }, 1000)
})

onBeforeUnmount(() => {
  if (clockTimer !== null) {
    clearInterval(clockTimer)
  }
  mediaQuery?.removeEventListener('change', handleMediaChange)
  window.removeEventListener('online', updateOnline)
  window.removeEventListener('offline', updateOnline)
})
</script>
