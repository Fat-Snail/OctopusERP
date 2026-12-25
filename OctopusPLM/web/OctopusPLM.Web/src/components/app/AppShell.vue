<script setup lang="ts">
import ModuleRail from './ModuleRail.vue'
import SubMenu from './SubMenu.vue'
import TopBar from './TopBar.vue'
import WorkspaceTabs from './WorkspaceTabs.vue'
</script>

<template>
  <div class="flex h-full bg-background overflow-hidden">
    <!-- 56px module rail（保留跨系统图标、设置入口与版本号徽标） -->
    <ModuleRail active-module="plm" />

    <!-- 200px sub menu -->
    <SubMenu />

    <!-- Main content area -->
    <div class="flex-1 min-w-0 flex flex-col overflow-hidden">
      <TopBar />
      <WorkspaceTabs />
      <main class="flex-1 overflow-y-auto bg-[var(--subtle)]">
        <slot />
      </main>
    </div>
  </div>
</template>
