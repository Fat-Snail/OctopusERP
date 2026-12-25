<script setup lang="ts">
import { ref, computed, onMounted, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { usePlmPermsStore } from '@/store/modules/plmPerms'
import { getMyMenus, type MenuNode } from '@/api/access'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'

const route = useRoute()
const router = useRouter()
const permsStore = usePlmPermsStore()

// 权限清单在此拉一次：侧边栏在所有内页都渲染，store 是全局的。
// 权限清单在此拉一次：菜单按权限码过滤，管理/运维类菜单无权限时不显示。
onMounted(async () => {
  await permsStore.fetchPerms()
  try {
    const result = await getMyMenus()
    remoteNodes.value = result.menus
    menuSource.value = result.source
  } catch {
    remoteNodes.value = []
    menuSource.value = 'local'
  }
})

interface NavItem {
  label: string
  path: string
  perm?: string
  disabled?: boolean
}
interface NavGroup {
  group: string
  items: NavItem[]
}

// UMC 下发的扁平节点；为空时退回本地 groups
const remoteNodes = ref<MenuNode[]>([])
const menuSource = ref<'umc' | 'local' | 'anonymous' | 'unknown'>('unknown')

function groupsFromRemote(nodes: MenuNode[]): NavGroup[] {
  const rootIds = new Set(nodes.filter(n => n.parentId === 0 && n.menuType === 'M').map(n => n.menuId))
  const groupNodes = nodes.filter(n => rootIds.has(n.parentId) && n.menuType === 'M')
  return groupNodes.map(g => ({
    group: g.menuName,
    items: nodes
      .filter(n => n.parentId === g.menuId && n.menuType === 'C')
      .sort((a, b) => a.orderNum - b.orderNum)
      .map(n => ({ label: n.menuName, path: n.path, perm: (n as { permission?: string }).permission })),
  })).filter(g => g.items.length > 0)
}

// 管理/运维类菜单按权限码过滤；无权限时整项不显示。
// 读端点对全员开放，所以业务菜单不标 perm、恒显示。
function visibleGroups(): NavGroup[] {
  const raw = menuSource.value === 'umc' ? groupsFromRemote(remoteNodes.value)
    : menuSource.value === 'local' ? localGroups : []
  return raw
    .map(g => ({ ...g, items: g.items.filter(i => !i.perm || permsStore.hasPerm(i.perm)) }))
    .filter(g => g.items.length > 0)
}

const groups = computed<NavGroup[]>(visibleGroups)

const { registerMenus } = useWorkspaceTabs()
watch(groups, gs => registerMenus(gs.flatMap(g => g.items.map(i => ({ path: i.path, title: i.label, group: g.group })))), { immediate: true })

const localGroups: NavGroup[] = [
  {
    group: '商品',
    items: [
      { label: '商品列表', path: '/plm/product' },
    ],
  },
  {
    group: '类目',
    items: [
      { label: '类目管理', path: '/plm/category/manage' },
      { label: '类目模型', path: '/plm/category-model' },
    ],
  },
  {
    group: '渠道',
    items: [
      { label: '渠道映射', path: '/plm/channel' },
    ],
  },
  {
    group: '设计',
    items: [
      { label: '制造版本管理', path: '/plm/manufacturing' },
      { label: '物料库', path: '/plm/material' },
    ],
  },
  {
    group: '系统',
    items: [
      { label: '模型管理', path: '/plm/system/model', perm: 'plm:vector:admin' },
    ],
  },
  {
    group: '个人',
    items: [
      { label: '个人中心', path: '/plm/profile' },
    ],
  },
]

function isActive(path: string) {
  return route.path === path || route.path.startsWith(path + '/')
}

function handleClick(item: NavItem) {
  if (item.disabled) return
  router.push(item.path)
}
</script>

<template>
  <nav class="w-[200px] shrink-0 bg-card border-r border-border flex flex-col">
    <!-- Module header -->
    <div class="px-3.5 pt-3.5 pb-2.5 border-b border-border shrink-0">
      <div class="text-[13px] font-semibold text-foreground">PLM</div>
      <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">商品生命周期管理</div>
    </div>

    <!-- Nav groups -->
    <div class="flex-1 overflow-y-auto py-2 px-2 scrollbar-thin">
      <div v-for="grp in groups" :key="grp.group" class="mb-3">
        <div class="text-[10px] uppercase tracking-[0.06em] font-medium text-muted-foreground px-2 py-1.5">
          {{ grp.group }}
        </div>
        <button
          v-for="item in grp.items"
          :key="item.path"
          :disabled="item.disabled"
          :class="cn(
            'w-full flex items-center gap-2 px-2 h-[var(--row-h)] rounded-[var(--radius)] text-[12px] transition-colors cursor-pointer border-0 text-left',
            isActive(item.path)
              ? 'bg-primary-soft text-primary-soft-fg font-medium'
              : 'text-muted-foreground hover:bg-muted hover:text-foreground',
            item.disabled && 'opacity-40 cursor-not-allowed hover:bg-transparent hover:text-muted-foreground'
          )"
          @click="handleClick(item)"
        >
          <span class="flex-1 truncate">{{ item.label }}</span>
        </button>
      </div>
    </div>
  </nav>
</template>
