<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import { getMyMenus, type MenuNode } from '@/api/access'

const route = useRoute()
const router = useRouter()
const permsStore = useMesPermsStore()

// 权限清单在此拉一次：侧边栏在所有内页都渲染，store 是全局的。
// MES 的菜单不按权限隐藏（读端点对全员开放），只有写动作受控。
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
  const raw: NavGroup[] = remoteNodes.value.length
    ? [...groupsFromRemote(remoteNodes.value)]
    : localGroups.map(g => ({ ...g, items: [...g.items] }))
  if (remoteNodes.value.length) {
    // MES 菜单不按权限隐藏（读端点对全员开放）：若 UMC 下发菜单滞后（未含新增 MES 菜单），
    // 用本地清单补齐缺失入口（含 /mrp 与 YE-34 工作台/询价/模具/IQC/绩效）。
    for (const lg of localGroups) {
      for (const item of lg.items) {
        if (raw.some(g => g.items.some(i => i.path === item.path))) continue
        let grp = raw.find(g => g.group === lg.group)
        if (!grp) { grp = { group: lg.group, items: [] }; raw.push(grp) }
        grp.items.push(item)
      }
    }
  }
  return raw
    .map(g => ({ ...g, items: g.items.filter(i => !i.perm || permsStore.hasPerm(i.perm)) }))
    .filter(g => g.items.length > 0)
}

const groups = computed<NavGroup[]>(visibleGroups)

const localGroups: NavGroup[] = [
  {
    group: '工作',
    items: [
      { label: '生产看板', path: '/home' },
      { label: '采购工作台', path: '/buyer-workbench' },
      { label: 'MC 物控工作台', path: '/mc-workbench' },
    ],
  },
  {
    group: '计划',
    items: [
      { label: 'MRP 供需计划', path: '/mrp' },
    ],
  },
  {
    group: '采购',
    items: [
      { label: '供应商管理', path: '/supplier' },
      { label: '采购订单', path: '/purchase' },
      { label: '询价管理', path: '/rfq' },
      { label: '模具台账', path: '/tooling' },
      { label: '来料检验', path: '/iqc' },
      { label: '供应商绩效', path: '/supplier-scorecard' },
    ],
  },
  {
    group: '生产',
    items: [
      { label: '工单管理', path: '/workorder' },
      { label: '服装春夏排程', path: '/garment-schedule' },
      { label: '通用生产排程', path: '/scheduling' },
      { label: 'PLM 同步管理', path: '/plm-sync', perm: 'mes:product:manage' },
      { label: '车间组管理', path: '/garment-team' },
      { label: '设备 OEE', path: '/oee' },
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
      <div class="text-[13px] font-semibold text-foreground">MES 生产采购</div>
      <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">MES</div>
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
