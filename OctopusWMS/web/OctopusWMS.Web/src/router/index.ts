import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import { oidcService } from '@/services/oidcService'

const routes: RouteRecordRaw[] = [
  {
    path: '/login',
    name: 'Login',
    component: () => import('@/views/LoginView.vue'),
    meta: { requiresAuth: false }
  },
  {
    path: '/callback',
    name: 'Callback',
    component: () => import('@/views/CallbackView.vue'),
    meta: { requiresAuth: false }
  },
  {
    path: '/',
    component: () => import('@/layouts/AppLayout.vue'),
    meta: { requiresAuth: true },
    redirect: '/home',
    children: [
      {
        path: 'home',
        name: 'Home',
        component: () => import('@/views/HomeView.vue'),
        meta: { title: '库存看板' }
      },
      {
        path: 'cross-border-dashboard',
        name: 'CrossBorderDashboard',
        component: () => import('@/views/dashboard/CrossBorderDashboardView.vue'),
        meta: { title: '跨境工作台' }
      },
      {
        path: 'documents',
        name: 'Documents',
        component: () => import('@/views/documents/DocumentCenterView.vue'),
        meta: { title: '单据文档中心' }
      },
      {
        path: 'audit',
        name: 'AuditCenter',
        component: () => import('@/views/audit/AuditCenterView.vue'),
        meta: { title: '审计与告警中心', perm: 'wms:audit:manage' }
      },
      {
        path: 'billing',
        name: 'Billing',
        component: () => import('@/views/billing/BillingView.vue'),
        meta: { title: '仓储计费引擎', perm: 'wms:billing:manage' }
      },
      {
        path: 'permissions',
        name: 'DataScope',
        component: () => import('@/views/permission/DataScopeView.vue'),
        meta: { title: '数据权限范围', perm: 'wms:scope:manage' }
      },
      {
        path: 'qc',
        name: 'QcOrders',
        component: () => import('@/views/qc/QcOrderView.vue'),
        meta: { title: '退货质检分级' }
      },
      {
        path: 'outbound-intercept',
        name: 'OutboundIntercept',
        component: () => import('@/views/outbound/OutboundInterceptView.vue'),
        meta: { title: '出库拦截与合拆单' }
      },
      {
        path: 'replenishment',
        name: 'Replenishment',
        component: () => import('@/views/replenishment/ReplenishmentView.vue'),
        meta: { title: '补货建议' }
      },
      {
        path: 'inventory-share',
        name: 'InventoryShare',
        component: () => import('@/views/inventory-share/InventoryShareView.vue'),
        meta: { title: '多渠道库存共享' }
      },
      {
        path: 'rma',
        name: 'Rma',
        component: () => import('@/views/rma/RmaView.vue'),
        meta: { title: '退货授权 RMA' }
      },
      {
        path: 'warehouse',
        name: 'WarehouseList',
        component: () => import('@/views/warehouse/WarehouseListView.vue'),
        meta: { title: '仓库管理' }
      },
      {
        path: 'inventory',
        name: 'Inventory',
        component: () => import('@/views/inventory/InventoryView.vue'),
        meta: { title: '库存查询' }
      },
      {
        path: 'inbound',
        name: 'Inbound',
        component: () => import('@/views/inbound/InboundView.vue'),
        meta: { title: '入库管理' }
      },
      {
        path: 'outbound',
        name: 'Outbound',
        component: () => import('@/views/outbound/OutboundView.vue'),
        meta: { title: '出库管理' }
      },
      {
        path: 'stocktake',
        name: 'Stocktake',
        component: () => import('@/views/stocktake/StocktakeView.vue'),
        meta: { title: '盘点管理' }
      },
      {
        path: 'customs-products',
        name: 'CustomsProducts',
        component: () => import('@/views/customs/CustomsProductView.vue'),
        meta: { title: '商品跨境档案' }
      },
      {
        path: 'sku-mappings',
        name: 'SkuMappings',
        component: () => import('@/views/sku-mapping/SkuMappingView.vue'),
        meta: { title: '平台 SKU 映射' }
      },
      {
        path: 'headway',
        name: 'Headway',
        component: () => import('@/views/headway/HeadwayView.vue'),
        meta: { title: '头程运输单' }
      },
      {
        path: 'asn',
        name: 'Asn',
        component: () => import('@/views/asn/AsnView.vue'),
        meta: { title: 'ASN 预约到货' }
      },
      {
        path: 'stock-ledger',
        name: 'StockLedger',
        component: () => import('@/views/stock-ledger/StockLedgerView.vue'),
        meta: { title: '库存流水账' }
      },
      {
        path: 'cross-border-stock',
        name: 'CrossBorderStock',
        component: () => import('@/views/cross-border-stock/CrossBorderInventoryView.vue'),
        meta: { title: '跨境库存总览' }
      },
      {
        path: 'fulfillment',
        name: 'Fulfillment',
        component: () => import('@/views/fulfillment/FulfillmentView.vue'),
        meta: { title: '履约路由' }
      },
      {
        path: 'shipping-labels',
        name: 'ShippingLabels',
        component: () => import('@/views/shipping-label/ShippingLabelView.vue'),
        meta: { title: '国际面单' }
      },
      {
        path: 'tracking',
        name: 'Tracking',
        component: () => import('@/views/tracking/TrackingView.vue'),
        meta: { title: '物流轨迹' }
      },
      {
        path: 'tracking/alerts',
        name: 'TrackingAlerts',
        component: () => import('@/views/cross-border/TrackingAlertsView.vue'),
        meta: { title: '轨迹异常告警' }
      },
      {
        path: 'currency/rates',
        name: 'ExchangeRates',
        component: () => import('@/views/cross-border/ExchangeRatesView.vue'),
        meta: { title: '多币种汇率' }
      },
      {
        path: 'currency/amounts',
        name: 'CurrencyAmounts',
        component: () => import('@/views/cross-border/CurrencyAmountsView.vue'),
        meta: { title: '双金额台账' }
      },
      {
        path: 'packing/lists',
        name: 'PackingLists',
        component: () => import('@/views/cross-border/PackingListsView.vue'),
        meta: { title: '装箱单' }
      },
      {
        path: 'packing/bills',
        name: 'BillsOfLading',
        component: () => import('@/views/cross-border/BillsOfLadingView.vue'),
        meta: { title: '提单' }
      },
      {
        path: 'serials',
        name: 'SerialNumbers',
        component: () => import('@/views/cross-border/SerialNumbersView.vue'),
        meta: { title: '序列号追溯' }
      },
      {
        path: 'serials/orders',
        name: 'LabelingOrders',
        component: () => import('@/views/cross-border/LabelingOrdersView.vue'),
        meta: { title: '贴标换标作业' }
      },
      {
        path: 'customs-documents',
        name: 'CustomsDocuments',
        component: () => import('@/views/cross-border/CustomsDocumentsView.vue'),
        meta: { title: '报关报检单据' }
      },
      {
        path: 'tax/rates',
        name: 'TaxRates',
        component: () => import('@/views/cross-border/TaxRatesView.vue'),
        meta: { title: '关税税率表' }
      },
      {
        path: 'compliance/rules',
        name: 'ComplianceRules',
        component: () => import('@/views/cross-border/ComplianceRulesView.vue'),
        meta: { title: '禁限运规则' }
      },
      {
        path: 'customs-clearance',
        name: 'CustomsClearance',
        component: () => import('@/views/cross-border/CustomsClearanceView.vue'),
        meta: { title: '清关单' }
      },
      {
        path: 'customs-clearance/exceptions',
        name: 'ClearanceExceptions',
        component: () => import('@/views/cross-border/ClearanceExceptionsView.vue'),
        meta: { title: '清关异常单' }
      },
      // YE-35 生产仓（蔡明）：五大环节作业页 + 看板。读全员开放，写由后端 wms:production:manage 门禁。
      {
        path: 'production-board',
        name: 'ProductionBoard',
        component: () => import('@/views/production/ProductionBoardView.vue'),
        meta: { title: '生产仓看板' }
      },
      {
        path: 'putaway',
        name: 'Putaway',
        component: () => import('@/views/production/PutawayView.vue'),
        meta: { title: '收货上架' }
      },
      {
        path: 'production-picking',
        name: 'ProductionPicking',
        component: () => import('@/views/production/ProductionPickingView.vue'),
        meta: { title: '齐套发料' }
      },
      {
        path: 'line-side',
        name: 'LineSide',
        component: () => import('@/views/production/LineSideView.vue'),
        meta: { title: '线边补料' }
      },
      {
        path: 'material-return',
        name: 'MaterialReturn',
        component: () => import('@/views/production/MaterialReturnView.vue'),
        meta: { title: '退料与余料' }
      },
      {
        path: 'cycle-count',
        name: 'CycleCount',
        component: () => import('@/views/production/CycleCountView.vue'),
        meta: { title: '循环盘点' }
      },
    ]
  },
  {
    path: '/403',
    name: 'NoPermission',
    component: () => import('@/views/NoPermissionView.vue'),
    meta: { title: '无权限访问', requiresAuth: true }
  },
  {
    path: '/:pathMatch(.*)*',
    redirect: '/home'
  }
]

const router = createRouter({
  history: createWebHistory(),
  routes
})

router.beforeEach(async (to, _from, next) => {
  if (to.meta['requiresAuth'] === false) {
    if (oidcService.isLoggedIn() && to.path === '/login') next('/home')
    else next()
    return
  }
  if (!oidcService.isLoggedIn()) {
    // 保留原始地址（含 ?keyword=），登录回跳后直达目标页
    next({ path: '/login', query: { redirect: to.fullPath } })
    return
  }
  const perm = to.meta['perm'] as string | undefined
  if (perm) {
    const { useWmsPermsStore } = await import('@/store/modules/wmsPerms')
    const store = useWmsPermsStore()
    if (!store.loaded) await store.fetchPerms()
    if (!store.hasPerm(perm)) {
      next({ path: '/403', query: { perm, from: to.fullPath } })
      return
    }
  }
  next()
})

export default router
