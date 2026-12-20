<template>
  <div class="grid grid-cols-3 gap-[10px]">
    <UButton
      v-for="digit in DIGITS"
      :key="digit"
      :label="digit"
      :disabled="props.disabled"
      color="neutral"
      variant="soft"
      class="h-[52px] cursor-pointer justify-center rounded-[14px] border border-kiosk-line bg-kiosk-key text-xl font-semibold text-kiosk-ink hover:bg-kiosk-line active:bg-kiosk-line"
      @click="emit('digit', digit)"
    />
    <UButton
      label="⌫"
      aria-label="Backspace"
      :disabled="props.disabled"
      color="neutral"
      variant="ghost"
      class="h-[52px] cursor-pointer justify-center rounded-[14px] text-[15px] font-semibold text-kiosk-muted hover:bg-kiosk-key"
      @click="emit('backspace')"
    />
    <UButton
      label="0"
      :disabled="props.disabled"
      color="neutral"
      variant="soft"
      class="h-[52px] cursor-pointer justify-center rounded-[14px] border border-kiosk-line bg-kiosk-key text-xl font-semibold text-kiosk-ink hover:bg-kiosk-line active:bg-kiosk-line"
      @click="emit('digit', '0')"
    />
    <UButton
      label="C"
      aria-label="Clear"
      :disabled="props.disabled"
      color="neutral"
      variant="ghost"
      class="h-[52px] cursor-pointer justify-center rounded-[14px] text-[15px] font-semibold text-kiosk-muted hover:bg-kiosk-key"
      @click="emit('clear')"
    />
  </div>
</template>

<script setup lang="ts">
interface Props {
  disabled?: boolean
}

const props = withDefaults(defineProps<Props>(), {
  disabled: false,
})

const emit = defineEmits<{
  digit: [digit: string]
  backspace: []
  clear: []
}>()

const DIGITS = ['1', '2', '3', '4', '5', '6', '7', '8', '9'] as const
</script>
