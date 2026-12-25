<script setup lang="ts">
import { watch } from 'vue'
import { useRoute } from 'vue-router'
import ModuleRail from './ModuleRail.vue'
import SubMenu from './SubMenu.vue'
import TopBar from './TopBar.vue'
import WorkspaceTabs from './WorkspaceTabs.vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useToast } from '@/composables/useToast'

const route = useRoute()
const { syncFromRoute } = useWorkspaceTabs()
const { message, kind } = useToast()

watch(() => route.path, path => {
  syncFromRoute(path, route.meta['title'] as string | undefined)
}, { immediate: true })
</script>

<template>
  <div class="flex h-full bg-background overflow-hidden">
    <!-- 56px module rail -->
    <ModuleRail active-module="wms" />

    <!-- 200px sub menu (UMC 三级菜单树) -->
    <SubMenu />

    <!-- Main content area -->
    <div class="flex-1 min-w-0 flex flex-col overflow-hidden">
      <TopBar />
      <WorkspaceTabs />
      <main class="flex-1 overflow-y-auto bg-[var(--subtle)]">
        <slot />
      </main>
    </div>

    <div
      v-if="message"
      class="fixed bottom-5 left-1/2 -translate-x-1/2 z-[60] px-4 py-2 rounded-[var(--radius-lg)] border border-border bg-card shadow-lg text-[12px] flex items-center gap-2"
      :class="kind === 'error' ? 'text-destructive' : 'text-foreground'"
    >
      <span class="w-1.5 h-1.5 rounded-full" :class="kind === 'error' ? 'bg-destructive' : 'bg-success'" />
      {{ message }}
    </div>
  </div>
</template>
