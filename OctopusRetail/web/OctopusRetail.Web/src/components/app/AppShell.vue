<script setup lang="ts">
import ModuleRail from './ModuleRail.vue'
import SubMenu from './SubMenu.vue'
import TopBar from './TopBar.vue'
import WorkspaceTabs from './WorkspaceTabs.vue'

const emit = defineEmits<{ (e: 'logout'): void }>()
</script>

<template>
  <div class="flex h-screen overflow-hidden" style="background: var(--bg); color: var(--foreground)">
    <!-- 56px 品牌导轨（Retail 独立身份域，不嵌入跨系统跳转） -->
    <ModuleRail />
    <!-- 200px 二级菜单 -->
    <SubMenu />
    <div class="flex min-w-0 flex-1 flex-col overflow-hidden">
      <TopBar @logout="emit('logout')" />
      <WorkspaceTabs />
      <main class="flex-1 overflow-y-auto" style="background: var(--subtle)">
        <slot />
      </main>
    </div>
  </div>
</template>
