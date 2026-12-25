<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import Icon from '@/components/Icon.vue'
import WorkspaceSwitcher from '@/components/WorkspaceSwitcher.vue'
import UserMenu from '@/components/app/UserMenu.vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { usePreferences } from '@/composables/usePreferences'
import { useWorkspaceStore } from '@/stores/workspace'

const emit = defineEmits<{ (e: 'logout'): void }>()

const route = useRoute()
const workspace = useWorkspaceStore()
const { metaOf } = useWorkspaceTabs()
const { theme, density, toggleTheme, toggleDensity } = usePreferences()

const breadcrumbs = computed(() => {
  const title = route.meta['title'] as string | undefined
  if (!title) return ['OctopusRetail']
  const group = metaOf(route.path)?.group
  return group ? ['OctopusRetail', group, title] : ['OctopusRetail', title]
})

const densityLabel = computed(() =>
  density.value === 'compact' ? '紧凑' : density.value === 'comfy' ? '宽松' : '标准'
)
</script>

<template>
  <header class="flex h-12 shrink-0 items-center gap-3 border-b px-4"
    style="background: var(--card); border-color: var(--border)">
    <div class="flex items-center gap-1.5 text-[12px]" style="color: var(--muted)">
      <template v-for="(crumb, i) in breadcrumbs" :key="i">
        <span :style="i === breadcrumbs.length - 1 ? { color: 'var(--foreground)', fontWeight: 500 } : {}">{{ crumb }}</span>
        <span v-if="i < breadcrumbs.length - 1" class="text-[10px]">›</span>
      </template>
    </div>

    <div class="flex-1" />

    <!-- 保留 Retail 原有 WorkspaceSwitcher：服务端按 Keycloak groups 校验 X-Tenant-Id -->
    <WorkspaceSwitcher v-if="workspace.hasWorkspaces" />

    <button
      type="button"
      class="flex h-8 w-8 cursor-pointer items-center justify-center rounded-[var(--radius)] border-0 bg-transparent transition-colors hover:opacity-80"
      :title="theme === 'dark' ? '切换浅色' : '切换深色'"
      @click="toggleTheme"
    >
      <Icon :name="theme === 'dark' ? 'sun' : 'moon'" :size="15" />
    </button>
    <button
      type="button"
      class="flex h-8 cursor-pointer items-center gap-1 rounded-[var(--radius)] border-0 bg-transparent px-2 text-[11px] transition-colors hover:opacity-80"
      :title="`表格密度：${densityLabel}（点击切换）`"
      @click="toggleDensity"
    >
      <Icon name="rows" :size="14" /><span>{{ densityLabel }}</span>
    </button>

    <UserMenu @logout="emit('logout')" />
  </header>
</template>
