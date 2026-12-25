<script setup lang="ts">
import { ref, computed, watch, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { ChevronLeft, ChevronRight } from '@lucide/vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useWmsPermsStore } from '@/store/modules/wmsPerms'
import { getMyMenus, type MenuNode } from '@/api/access'

const route = useRoute()
const router = useRouter()
const permsStore = useWmsPermsStore()

// 权限清单在此拉一次即可：侧边栏在所有内页都渲染，且 store 是全局的。
// 注意 WMS 的菜单**不按权限隐藏**（读端点对全员开放），只有写动作按钮受控。
onMounted(async () => {
  await permsStore.fetchPerms()
  try {
    const result = await getMyMenus()
    remoteNodes.value = result.menus
    menuSource.value = result.source
  } catch {
    // UMC 不可达时保留本地 groups，不锁死侧边栏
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

/** 把 UMC 扁平节点（M→M→C 三层）转成侧边栏分组 */
function groupsFromRemote(nodes: MenuNode[]): NavGroup[] {
  const byId = new Map(nodes.map(n => [n.menuId, n]))
  // 根 M（parentId=0）下的 M 为分组，其下 C 为菜单项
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

const { registerMenus } = useWorkspaceTabs()
watch(groups, gs => registerMenus(gs.flatMap(g => g.items.map(i => ({ path: i.path, title: i.label, group: g.group })))), { immediate: true })

const localGroups: NavGroup[] = [
  {
    group: '工作',
    items: [
      { label: '库存看板', path: '/home' },
      { label: '跨境工作台', path: '/cross-border-dashboard' },
    ],
  },
  {
    group: '仓库',
    items: [
      { label: '仓库管理', path: '/warehouse' },
      { label: '库存查询', path: '/inventory' },
    ],
  },
  {
    group: '作业',
    items: [
      { label: '入库管理', path: '/inbound' },
      { label: '出库管理', path: '/outbound' },
      { label: '盘点管理', path: '/stocktake' },
    ],
  },
  {
    group: '生产仓',
    items: [
      { label: '生产仓看板', path: '/production-board' },
      { label: '收货上架', path: '/putaway' },
      { label: '齐套发料', path: '/production-picking' },
      { label: '线边补料', path: '/line-side' },
      { label: '退料与余料', path: '/material-return' },
      { label: '循环盘点', path: '/cycle-count' },
    ],
  },
  {
    group: '跨境主数据',
    items: [
      { label: '商品跨境档案', path: '/customs-products' },
      { label: '平台 SKU 映射', path: '/sku-mappings' },
    ],
  },
  {
    group: '头程与入库',
    items: [
      { label: '头程运输单', path: '/headway' },
      { label: 'ASN 预约到货', path: '/asn' },
      { label: '装箱单', path: '/packing/lists' },
      { label: '提单', path: '/packing/bills' },
    ],
  },
  {
    group: '库存与仓内',
    items: [
      { label: '跨境库存总览', path: '/cross-border-stock' },
      { label: '库存流水账', path: '/stock-ledger' },
      { label: '序列号追溯', path: '/serials' },
      { label: '贴标换标作业', path: '/serials/orders' },
      { label: '补货建议', path: '/replenishment' },
      { label: '多渠道库存共享', path: '/inventory-share' },
    ],
  },
  {
    group: '履约与出库',
    items: [
      { label: '履约路由', path: '/fulfillment' },
      { label: '国际面单', path: '/shipping-labels' },
      { label: '物流轨迹', path: '/tracking' },
      { label: '轨迹异常告警', path: '/tracking/alerts' },
      { label: '出库拦截与合拆单', path: '/outbound-intercept' },
    ],
  },
  {
    group: '税费与合规',
    items: [
      { label: '报关报检单据', path: '/customs-documents' },
      { label: '关税税率表', path: '/tax/rates' },
      { label: '禁限运规则', path: '/compliance/rules' },
      { label: '清关单', path: '/customs-clearance' },
      { label: '清关异常单', path: '/customs-clearance/exceptions' },
    ],
  },
  {
    group: '逆向物流',
    items: [
      { label: '退货授权 RMA', path: '/rma' },
      { label: '退货质检分级', path: '/qc' },
    ],
  },
  {
    group: '计费与系统',
    items: [
      { label: '仓储计费引擎', path: '/billing', perm: 'wms:billing:manage' },
      { label: '多币种汇率', path: '/currency/rates' },
      { label: '双金额台账', path: '/currency/amounts' },
      { label: '单据文档中心', path: '/documents' },
      { label: '审计与告警中心', path: '/audit', perm: 'wms:audit:manage' },
      { label: '数据权限范围', path: '/permissions', perm: 'wms:scope:manage' },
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
        <div class="text-[13px] font-semibold text-foreground truncate">WMS 仓储管理</div>
        <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">WMS · UMC 菜单</div>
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
