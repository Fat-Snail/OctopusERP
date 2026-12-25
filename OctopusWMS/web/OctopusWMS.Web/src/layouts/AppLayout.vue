<script setup lang="ts">
import AppShell from '@/components/app/AppShell.vue'
</script>

<template>
  <AppShell>
    <router-view v-slot="{ Component, route }">
      <KeepAlive :max="12">
        <component :is="Component" :key="route.fullPath" />
      </KeepAlive>
    </router-view>
  </AppShell>
</template>
