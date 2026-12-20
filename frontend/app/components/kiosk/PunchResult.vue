<template>
  <div
    class="absolute inset-0 z-20 flex flex-col items-center justify-center bg-kiosk-success p-[30px] text-center text-white"
    role="status"
    aria-live="polite"
  >
    <div class="mb-5 flex h-[86px] w-[86px] animate-kiosk-pop items-center justify-center rounded-full bg-white/[0.18]">
      <svg
        width="42"
        height="42"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        stroke-width="3"
        stroke-linecap="round"
        stroke-linejoin="round"
        aria-hidden="true"
      >
        <path d="M20 6L9 17l-5-5" />
      </svg>
    </div>
    <h2 class="text-[25px] font-extrabold">
      {{ props.title }}
    </h2>
    <div class="mt-[10px] text-[46px] font-extrabold tracking-[-0.02em] tabular-nums">
      {{ props.time }}
    </div>
    <div class="mt-[14px] text-[14px] opacity-90">
      {{ props.bye }}
    </div>
  </div>
</template>

<script setup lang="ts">
interface Props {
  title: string
  time: string
  bye: string
}

const props = defineProps<Props>()
</script>
