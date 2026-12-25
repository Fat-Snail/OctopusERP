<script setup lang="ts">
import ModuleRail from './ModuleRail.vue'
import SubMenu from './SubMenu.vue'
import TopBar from './TopBar.vue'
import WorkspaceTabs from './WorkspaceTabs.vue'

defineProps<{
  pendingCount?: number
  unreadCount?: number
}>()
</script>

<template>
  <div class="flex h-full bg-background overflow-hidden">
    <ModuleRail active-module="oa" />
    <SubMenu :pending-count="pendingCount" :unread-notice-count="unreadCount" />
    <div class="flex-1 min-w-0 flex flex-col overflow-hidden">
      <TopBar :unread-count="unreadCount" />
      <WorkspaceTabs />
      <main class="flex-1 overflow-y-auto bg-[var(--subtle)]">
        <slot />
      </main>
    </div>
  </div>
</template>
