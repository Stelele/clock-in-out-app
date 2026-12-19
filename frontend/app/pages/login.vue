<template>
  <main class="flex min-h-screen items-center justify-center bg-kiosk-bg px-4 py-8 text-kiosk-ink antialiased">
    <UCard class="w-full max-w-[400px]" :ui="CARD_UI">
      <div class="mb-6 flex items-center gap-[9px] text-sm font-bold">
        <span class="h-[9px] w-[9px] rounded-full bg-kiosk-brand" />
        Clock In
      </div>
      <h1 class="text-[22px] font-bold tracking-[-0.02em]">
        Admin sign in
      </h1>
      <p class="mt-1 text-sm text-kiosk-muted">
        Head and deputy access to today's board.
      </p>

      <form class="mt-6 flex flex-col gap-4" @submit.prevent="handleSubmit">
        <UFormField label="Username" name="username" required>
          <UInput
            v-model="username"
            autocomplete="username"
            :disabled="submitting"
            class="w-full"
          />
        </UFormField>
        <UFormField label="Password" name="password" required>
          <UInput
            v-model="password"
            type="password"
            autocomplete="current-password"
            :disabled="submitting"
            class="w-full"
          />
        </UFormField>
        <p v-if="errorMessage !== null" class="text-[13px] text-kiosk-red" role="alert">
          {{ errorMessage }}
        </p>
        <UButton
          type="submit"
          label="Sign in"
          block
          :loading="submitting"
          color="primary"
          variant="solid"
          class="cursor-pointer rounded-xl bg-kiosk-brand py-3 font-semibold text-white hover:bg-[#0c5f58]"
        />
      </form>

      <div class="mt-5 text-center text-[12.5px] text-kiosk-faint">
        <NuxtLink to="/" class="hover:text-kiosk-brand">Back to kiosk</NuxtLink>
      </div>
    </UCard>
  </main>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import { useAuthStore } from '@/stores/auth-store'

definePageMeta({ name: 'login' })

const CARD_UI = {
  root: 'rounded-[18px] border border-kiosk-line bg-white shadow-[0_1px_2px_rgba(16,24,40,0.05)]',
  body: 'p-7',
}

const auth = useAuthStore()
const route = useRoute()

const username = ref('')
const password = ref('')
const submitting = ref(false)
const errorMessage = ref<string | null>(null)

const resolveRedirect = (): string => {
  const target = route.query.redirect
  if (typeof target === 'string' && target.startsWith('/') && !target.startsWith('//')) {
    return target
  }
  return '/dashboard'
}

const handleSubmit = async (): Promise<void> => {
  if (submitting.value) {
    return
  }
  errorMessage.value = null
  if (username.value.trim() === '' || password.value === '') {
    errorMessage.value = 'Enter your username and password.'
    return
  }
  submitting.value = true
  try {
    const loginError = await auth.login(username.value.trim(), password.value)
    if (loginError !== null) {
      errorMessage.value = loginError
      return
    }
    await navigateTo(resolveRedirect())
  } finally {
    submitting.value = false
  }
}
</script>
