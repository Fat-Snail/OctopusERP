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
        meta: { title: '人力概览', perm: 'hrm:home:view' }
      },
      {
        path: 'employees',
        name: 'Employees',
        component: () => import('@/views/EmployeesView.vue'),
        meta: { title: '员工档案', perm: 'hrm:employee:view' }
      },
      {
        path: 'payroll',
        name: 'Payroll',
        component: () => import('@/views/PayrollView.vue'),
        meta: { title: '薪资核算', perm: 'hrm:payroll:view' }
      },
      {
        path: 'leave-kpi',
        name: 'LeaveKpi',
        component: () => import('@/views/LeaveKpiView.vue'),
        meta: { title: '假期与绩效', perm: 'hrm:leave-kpi:view' }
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
    const { useHrmPermsStore } = await import('@/store/modules/hrmPerms')
    const store = useHrmPermsStore()
    if (!store.loaded) await store.fetchPerms()
    if (!store.hasPerm(perm)) {
      next({ path: '/403', query: { perm, from: to.fullPath } })
      return
    }
  }
  next()
})

export default router
