<script setup lang="ts">
import { onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { useWmsPermsStore } from '@/store/modules/wmsPerms'

const route = useRoute()
const router = useRouter()
const permsStore = useWmsPermsStore()

// 权限清单在此拉一次即可：侧边栏在所有内页都渲染，且 store 是全局的。
// 注意 WMS 的菜单**不按权限隐藏**（读端点对全员开放），只有写动作按钮受控。
onMounted(() => { permsStore.fetchPerms() })

interface NavItem {
  label: string
  path: string
}
interface NavGroup {
  group: string
  items: NavItem[]
}

const groups: NavGroup[] = [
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
      { label: '仓储计费引擎', path: '/billing' },
      { label: '多币种汇率', path: '/currency/rates' },
      { label: '双金额台账', path: '/currency/amounts' },
      { label: '单据文档中心', path: '/documents' },
      { label: '审计与告警中心', path: '/audit' },
      { label: '数据权限范围', path: '/permissions' },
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
      <div class="text-[13px] font-semibold text-foreground">WMS 仓储管理</div>
      <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">WMS</div>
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
