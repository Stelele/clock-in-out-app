<template>
  <main class="min-h-screen flex flex-col items-center justify-center gap-4 p-8">
    <h1 class="text-3xl font-semibold">
      Daily sheet
    </h1>
    <p class="text-neutral-500">
      Printable register placeholder.
    </p>
    <UButton to="/" label="Back to kiosk" />
  </main>
</template>

<script setup lang="ts">
definePageMeta({ name: 'sheet' })
</script>
