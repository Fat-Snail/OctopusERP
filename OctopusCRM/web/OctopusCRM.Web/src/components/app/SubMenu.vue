<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { useCrmPermsStore } from '@/store/modules/crmPerms'
import { getMyMenus, type MenuNode } from '@/api/access'

const route = useRoute()
const router = useRouter()
const permsStore = useCrmPermsStore()

// 权限清单在此拉一次：侧边栏在所有内页都渲染，store 是全局的。
// CRM 的菜单不按权限隐藏（读端点对全员开放），只有写动作受控。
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

function visibleGroups(): NavGroup[] {
  const raw = menuSource.value === 'umc' ? groupsFromRemote(remoteNodes.value)
    : menuSource.value === 'local' ? localGroups : []
  return raw
    .map(g => ({ ...g, items: g.items.filter(i => !i.perm || permsStore.hasPerm(i.perm)) }))
    .filter(g => g.items.length > 0)
}

const groups = computed<NavGroup[]>(visibleGroups)

const localGroups: NavGroup[] = [
  {
    group: '工作',
    items: [
      { label: '工作台', path: '/home' },
    ],
  },
  {
    group: '销售',
    items: [
      { label: '客户管理', path: '/customer' },
      { label: '线索管理', path: '/lead' },
      { label: '跟进提醒', path: '/follow-up' },
      { label: '跟进日志', path: '/follow-up-log' },
      { label: '询盘管理', path: '/inquiry' },
      { label: '报价管理', path: '/quote' },
      { label: '定价规则', path: '/pricing/rules' },
      { label: '合同管理', path: '/contract' },
    ],
  },
  {
    group: '分析',
    items: [
      { label: '销售流程看板', path: '/sales-workbench' },
      { label: '全链路 BI 看板', path: '/bi', perm: 'crm:payment:manage' },
    ],
  },
]

function isActive(path: string) {
  return route.path === path || route.path.startsWith(path + '/')
}
</script>

<template>
  <nav class="w-[200px] shrink-0 bg-card border-r border-border flex flex-col">
    <!-- Module header -->
    <div class="px-3.5 pt-3.5 pb-2.5 border-b border-border shrink-0">
      <div class="text-[13px] font-semibold text-foreground">CRM 客户关系</div>
      <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">CRM</div>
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
          :class="cn(
            'w-full flex items-center gap-2 px-2 h-[var(--row-h)] rounded-[var(--radius)] text-[12px] transition-colors cursor-pointer border-0 text-left',
            isActive(item.path)
              ? 'bg-primary-soft text-primary-soft-fg font-medium'
              : 'text-muted-foreground hover:bg-muted hover:text-foreground'
          )"
          @click="router.push(item.path)"
        >
          <span class="flex-1 truncate">{{ item.label }}</span>
        </button>
      </div>
    </div>
  </nav>
</template>
