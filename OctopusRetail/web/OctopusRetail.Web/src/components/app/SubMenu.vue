<script setup lang="ts">
import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'

interface NavItem { label: string; path: string; adminOnly?: boolean }
interface NavGroup { group: string; items: NavItem[] }

const route = useRoute()
const router = useRouter()
const workspace = useWorkspaceStore()

const groups = computed<NavGroup[]>(() => [
  {
    group: '工作空间',
    items: [
      { label: '工作空间', path: '/workspaces' },
      { label: '成员管理', path: '/members', adminOnly: true },
      { label: '邀请管理', path: '/invites', adminOnly: true },
    ],
  },
  {
    group: '商城',
    items: [
      { label: '商城前台', path: '/mall' },
      { label: '商品管理', path: '/mall/products', adminOnly: true },
    ],
  },
].map(g => ({ ...g, items: g.items.filter(i => !i.adminOnly || workspace.canInvite) }))
 .filter(g => g.items.length > 0))

const { registerMenus } = useWorkspaceTabs()
watch(groups, gs => registerMenus(gs.flatMap(g => g.items.map(i => ({ path: i.path, title: i.label, group: g.group })))), { immediate: true })

function isActive(path: string) {
  return route.path === path || route.path.startsWith(path + '/')
}
</script>

<template>
  <nav class="flex w-[200px] shrink-0 flex-col border-r" style="background: var(--card); border-color: var(--border)">
    <div class="shrink-0 border-b px-3.5 pb-2.5 pt-3.5" style="border-color: var(--border)">
      <div class="text-[13px] font-semibold" style="color: var(--foreground)">OctopusRetail</div>
      <div class="mt-0.5 font-mono text-[10.5px] tracking-[0.04em]" style="color: var(--muted)">租户工作台 · 独立身份域</div>
    </div>

    <div class="scrollbar-thin flex-1 overflow-y-auto px-2 py-2">
      <div v-for="grp in groups" :key="grp.group" class="mb-3">
        <div class="px-2 py-1.5 text-[10px] font-medium uppercase tracking-[0.06em]" style="color: var(--muted)">
          {{ grp.group }}
        </div>
        <button
          v-for="item in grp.items"
          :key="item.path"
          type="button"
          class="flex h-[var(--row-h)] w-full cursor-pointer items-center rounded-[var(--radius)] border-0 px-2 text-left text-[12px] transition-colors"
          :style="isActive(item.path)
            ? { background: 'var(--primary-soft)', color: 'var(--primary-soft-fg)', fontWeight: 500 }
            : { background: 'transparent', color: 'var(--muted)' }"
          @click="router.push(item.path)"
        >
          <span class="flex-1 truncate">{{ item.label }}</span>
        </button>
      </div>
    </div>
  </nav>
</template>
