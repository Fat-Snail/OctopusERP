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
