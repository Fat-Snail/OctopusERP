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
        meta: { title: '财务概览' }
      },
      {
        path: 'vouchers',
        name: 'Vouchers',
        component: () => import('@/views/VouchersView.vue'),
        meta: { title: '凭证管理', perm: 'fin:voucher:read' }
      },
      {
        path: 'accounts',
        name: 'Accounts',
        component: () => import('@/views/AccountsView.vue'),
        meta: { title: '会计科目', perm: 'fin:account:read' }
      },
      {
        path: 'ar-ap',
        name: 'ArAp',
        component: () => import('@/views/ArApView.vue'),
        meta: { title: '应收应付', perm: 'fin:ar:read' }
      },
      {
        path: 'periods',
        name: 'Periods',
        component: () => import('@/views/PeriodsView.vue'),
        meta: { title: '会计期间', perm: 'fin:period:read' }
      },
      {
        path: 'reports',
        name: 'Reports',
        component: () => import('@/views/ReportsView.vue'),
        meta: { title: '财务报表', perm: 'fin:report:read' }
      },
      {
        path: 'cost',
        name: 'Cost',
        component: () => import('@/views/CostView.vue'),
        meta: { title: '成本核算', perm: 'fin:cost:read' }
      },
    ]
  },
  {
    path: '/403',
    name: 'NoPermission',
    component: () => import('@/views/NoPermissionView.vue'),
    meta: { title: '无权限访问', requiresAuth: true }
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

  // 页面级权限：直接输 URL 也不能进未授权页面。
  // 权限清单由后端 /api/fin/my-perms 下发，首次进入时懒加载一次。
  const perm = to.meta['perm'] as string | undefined
  if (!perm) { next(); return }

  const { useFinPermsStore } = await import('@/store/modules/finPerms')
  const store = useFinPermsStore()
  if (!store.loaded) await store.fetchPerms()
  if (!store.hasPerm(perm)) {
    next({ path: '/403', query: { perm, from: to.fullPath } })
    return
  }
  next()
})

export default router
