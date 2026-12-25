<script setup lang="ts">
import { ref, computed, watch, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { ChevronLeft, ChevronRight } from '@lucide/vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import { getMyMenus, type MenuNode } from '@/api/access'

const route = useRoute()
const router = useRouter()
const permsStore = useMesPermsStore()

// 权限清单在此拉一次：侧边栏在所有内页都渲染，store 是全局的。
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

// UMC 下发的扁平节点；只有 UMC 真正不可达时才使用本地兜底菜单。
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
  // 精确遵循 UMC 的 RoleMenu 裁剪结果：菜单为空就是没有页面授权，不能再把本地全量菜单补回去。
  const raw: NavGroup[] = menuSource.value === 'umc'
    ? groupsFromRemote(remoteNodes.value)
    : menuSource.value === 'local'
      ? localGroups.map(g => ({ ...g, items: [...g.items] }))
      : []
  return raw
    .map(g => ({ ...g, items: g.items.filter(i => !i.perm || permsStore.hasPerm(i.perm)) }))
    .filter(g => g.items.length > 0)
}

const groups = computed<NavGroup[]>(visibleGroups)

const { registerMenus } = useWorkspaceTabs()
watch(groups, gs => registerMenus(gs.flatMap(g => g.items.map(i => ({ path: i.path, title: i.label, group: g.group })))), { immediate: true })

const localGroups: NavGroup[] = [
  {
    group: '工作',
    items: [
      { label: '生产看板', path: '/home' },
      { label: '采购工作台', path: '/buyer-workbench', perm: 'mes:workbench:buyer' },
      { label: 'MC 物控工作台', path: '/mc-workbench', perm: 'mes:workbench:mc' },
    ],
  },
  {
    group: '计划',
    items: [
      { label: 'MRP 供需计划', path: '/mrp', perm: 'mes:mrp:manage' },
    ],
  },
  {
    group: '采购',
    items: [
      { label: '供应商管理', path: '/supplier', perm: 'mes:supplier:manage' },
      { label: '采购订单', path: '/purchase', perm: 'mes:purchase:manage' },
      { label: '询价管理', path: '/rfq', perm: 'mes:rfq:manage' },
      { label: '模具台账', path: '/tooling', perm: 'mes:tooling:manage' },
      { label: '来料检验', path: '/iqc', perm: 'mes:iqc:manage' },
      { label: '供应商绩效', path: '/supplier-scorecard', perm: 'mes:milestone:manage' },
    ],
  },
  {
    group: '生产',
    items: [
      { label: '工单管理', path: '/workorder', perm: 'mes:workorder:manage' },
      { label: '服装春夏排程', path: '/garment-schedule', perm: 'mes:schedule:manage' },
      { label: '通用生产排程', path: '/scheduling', perm: 'mes:schedule:manage' },
      { label: 'PLM 同步管理', path: '/plm-sync', perm: 'mes:product:manage' },
      { label: '车间组管理', path: '/garment-team', perm: 'mes:team:manage' },
      { label: '设备 OEE', path: '/oee', perm: 'mes:schedule:manage' },
    ],
  },
]

function isActive(path: string) {
  return route.path === path || route.path.startsWith(path + '/')
}

const collapsed = ref(localStorage.getItem('octopus:menu-collapsed') === '1')
function toggleCollapsed() {
  collapsed.value = !collapsed.value
  localStorage.setItem('octopus:menu-collapsed', collapsed.value ? '1' : '0')
}
</script>

<template>
  <nav :class="cn('shrink-0 bg-card border-r border-border flex flex-col transition-[width]', collapsed ? 'w-[52px]' : 'w-[200px]')">
    <!-- Module header -->
    <div :class="cn('pt-3.5 pb-2.5 border-b border-border shrink-0 flex items-center', collapsed ? 'flex-col gap-1 px-1' : 'justify-between px-3.5')">
      <div v-if="!collapsed" class="min-w-0">
        <div class="text-[13px] font-semibold text-foreground truncate">MES 生产采购</div>
        <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">MES · UMC 菜单</div>
      </div>
      <button class="w-7 h-7 flex items-center justify-center rounded-[var(--radius)] text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" :title="collapsed ? '展开菜单' : '收起菜单'" @click="toggleCollapsed">
        <ChevronRight v-if="collapsed" :size="14" /><ChevronLeft v-else :size="14" />
      </button>
    </div>

    <!-- Nav groups -->
    <div :class="cn('flex-1 overflow-y-auto py-2 scrollbar-thin', collapsed ? 'px-1' : 'px-2')">
      <div v-for="grp in groups" :key="grp.group" class="mb-3">
        <div v-if="!collapsed" class="text-[10px] uppercase tracking-[0.06em] font-medium text-muted-foreground px-2 py-1.5">
          {{ grp.group }}
        </div>
        <button
          v-for="item in grp.items"
          :key="item.path"
          :class="cn(
            'w-full flex items-center justify-center gap-2 h-[var(--row-h)] rounded-[var(--radius)] text-[12px] transition-colors cursor-pointer border-0 text-left',
            collapsed ? 'px-0' : 'px-2',
            isActive(item.path)
              ? 'bg-primary-soft text-primary-soft-fg font-medium'
              : 'text-muted-foreground hover:bg-muted hover:text-foreground'
          )"
          @click="router.push(item.path)"
        >
          <span :class="collapsed ? 'truncate' : 'flex-1 truncate'" :title="item.label">{{ collapsed ? item.label.slice(0, 2) : item.label }}</span>
        </button>
      </div>
    </div>
  </nav>
</template>
