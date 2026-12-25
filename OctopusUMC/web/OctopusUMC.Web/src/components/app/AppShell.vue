<script setup lang="ts">
import ModuleRail from './ModuleRail.vue'
import SubMenu from './SubMenu.vue'
import TopBar from './TopBar.vue'
import WorkspaceTabs from './WorkspaceTabs.vue'
</script>

<template>
  <div class="flex h-full bg-background overflow-hidden">
    <ModuleRail active-module="user" />
    <SubMenu />
    <div class="flex-1 min-w-0 flex flex-col overflow-hidden">
      <TopBar />
      <WorkspaceTabs />
      <main class="flex-1 overflow-y-auto bg-[var(--subtle)]">
        <slot />
      </main>
    </div>
  </div>
</template>
