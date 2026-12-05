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
        meta: { title: '审计与告警中心' }
      },
      {
        path: 'billing',
        name: 'Billing',
        component: () => import('@/views/billing/BillingView.vue'),
        meta: { title: '仓储计费引擎' }
      },
      {
        path: 'permissions',
        name: 'DataScope',
        component: () => import('@/views/permission/DataScopeView.vue'),
        meta: { title: '数据权限范围' }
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
    ]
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

router.beforeEach((to, _from, next) => {
  if (to.meta['requiresAuth'] === false) {
    if (oidcService.isLoggedIn() && to.path === '/login') {
      next('/home')
    } else {
      next()
    }
  } else {
    if (!oidcService.isLoggedIn()) {
      next('/login')
    } else {
      next()
    }
  }
})

export default router
