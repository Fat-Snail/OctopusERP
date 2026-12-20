import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import { oidcService } from '@/services/oidcService'

const routes: RouteRecordRaw[] = [
  { path: '/login', name: 'Login', component: () => import('@/views/LoginView.vue'), meta: { requiresAuth: false } },
  { path: '/callback', name: 'Callback', component: () => import('@/views/CallbackView.vue'), meta: { requiresAuth: false } },
  {
    path: '/', component: () => import('@/layouts/AppLayout.vue'), meta: { requiresAuth: true }, redirect: '/home',
    children: [
      {
        path: 'home',
        name: 'Home',
        component: () => import('@/views/HomeView.vue'),
        meta: { title: '订单概览' }
      },
      {
        path: 'channels',
        name: 'Channels',
        component: () => import('@/views/ChannelsView.vue'),
        meta: { title: '渠道与店铺' }
      },
      {
        path: 'orders',
        name: 'Orders',
        component: () => import('@/views/OrdersView.vue'),
        meta: { title: '订单管理' }
      },
      {
        path: 'mappings',
        name: 'Mappings',
        component: () => import('@/views/MappingsView.vue'),
        meta: { title: 'SKU 映射' }
      },
      {
        path: 'after-sales',
        name: 'AfterSales',
        component: () => import('@/views/AfterSalesView.vue'),
        meta: { title: '售后管理' }
      },
      {
        path: 'order-rules',
        name: 'OrderRules',
        component: () => import('@/views/OrderRulesView.vue'),
        meta: { title: '订单规则', perm: 'oms:rule:manage' }
      },
      {
        path: 'inventory',
        name: 'Inventory',
        component: () => import('@/views/InventoryRulesView.vue'),
        meta: { title: '库存规则' }
      },
      {
        path: 'risk',
        name: 'Risk',
        component: () => import('@/views/RiskControlView.vue'),
        meta: { title: '风控复核', perm: 'oms:risk:manage' }
      },
    ]
  },
  {
    path: '/403',
    name: 'NoPermission',
    component: () => import('@/views/NoPermissionView.vue'),
    meta: { title: '无权限访问' }
  },
  { path: '/:pathMatch(.*)*', redirect: '/home' }
]

const router = createRouter({ history: createWebHistory(), routes })

router.beforeEach(async (to, _from, next) => {
  if (to.meta['requiresAuth'] === false) {
    if (oidcService.isLoggedIn() && to.path === '/login') next('/home')
    else next()
    return
  }
  if (!oidcService.isLoggedIn()) {
    next({ path: '/login', query: { redirect: to.fullPath } })
    return
  }
  const perm = to.meta['perm'] as string | undefined
  if (perm) {
    const { useOmsPermsStore } = await import('@/store/modules/omsPerms')
    const store = useOmsPermsStore()
    if (!store.loaded) await store.fetchPerms()
    if (!store.hasPerm(perm)) {
      next({ path: '/403', query: { perm, from: to.fullPath } })
      return
    }
  }
  next()
})

export default router
