<template>
  <main class="min-h-screen flex flex-col items-center justify-center gap-4 p-8">
    <h1 class="text-3xl font-semibold">
      Clock in
    </h1>
    <p class="text-neutral-500">
      Kiosk screen placeholder.
    </p>
    <UButton to="/dashboard" label="Admin dashboard" />
  </main>
</template>

<script setup lang="ts">
definePageMeta({ name: 'kiosk' })
</script>
