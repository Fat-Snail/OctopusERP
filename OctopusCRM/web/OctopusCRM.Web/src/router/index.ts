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
        meta: { title: '工作台' }
      },
      {
        path: 'customer',
        name: 'CustomerList',
        component: () => import('@/views/customer/CustomerListView.vue'),
        meta: { title: '客户管理' }
      },
      {
        path: 'lead',
        name: 'LeadList',
        component: () => import('@/views/lead/LeadListView.vue'),
        meta: { title: '线索管理' }
      },
      {
        path: 'follow-up',
        name: 'FollowUpReminderList',
        component: () => import('@/views/followup/FollowUpReminderListView.vue'),
        meta: { title: '跟进提醒' }
      },
      {
        path: 'follow-up-log',
        name: 'FollowUpLog',
        component: () => import('@/views/followup/FollowUpLogView.vue'),
        meta: { title: '跟进日志' }
      },
      {
        path: 'inquiry',
        name: 'InquiryList',
        component: () => import('@/views/inquiry/InquiryListView.vue'),
        meta: { title: '询盘管理' }
      },
      {
        path: 'quote',
        name: 'QuoteList',
        component: () => import('@/views/quote/QuoteListView.vue'),
        meta: { title: '报价管理' }
      },
      {
        path: 'quote/:id',
        name: 'QuoteWorkspace',
        component: () => import('@/views/quote/QuoteWorkspaceView.vue'),
        meta: { title: '报价工作台' }
      },
      {
        path: 'pricing/rules',
        name: 'PricingRules',
        component: () => import('@/views/quote/PricingRulesView.vue'),
        meta: { title: '定价规则' }
      },
      {
        path: 'contract',
        name: 'ContractList',
        component: () => import('@/views/contract/ContractListView.vue'),
        meta: { title: '合同管理' }
      },
      {
        path: 'sales-workbench',
        name: 'SalesWorkbench',
        component: () => import('@/views/workbench/SalesWorkbenchView.vue'),
        meta: { title: '销售流程看板' }
      },
      {
        path: 'bi',
        name: 'BiDashboard',
        component: () => import('@/views/bi/BiDashboardView.vue'),
        meta: { title: '全链路 BI 看板', perm: 'crm:payment:manage' }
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
    next({ path: '/login', query: { redirect: to.fullPath } })
    return
  }
  const perm = to.meta['perm'] as string | undefined
  if (perm) {
    const { useCrmPermsStore } = await import('@/store/modules/crmPerms')
    const store = useCrmPermsStore()
    if (!store.loaded) await store.fetchPerms()
    if (!store.hasPerm(perm)) {
      next({ path: '/403', query: { perm, from: to.fullPath } })
      return
    }
  }
  next()
})

export default router
