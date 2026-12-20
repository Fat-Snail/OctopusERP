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
        meta: { title: '生产看板' }
      },
      {
        path: 'supplier',
        name: 'SupplierList',
        component: () => import('@/views/supplier/SupplierListView.vue'),
        meta: { title: '供应商管理' }
      },
      {
        path: 'purchase',
        name: 'PurchaseOrderList',
        component: () => import('@/views/purchase/PurchaseOrderListView.vue'),
        meta: { title: '采购订单' }
      },
      {
        path: 'workorder',
        name: 'WorkOrderList',
        component: () => import('@/views/workorder/WorkOrderListView.vue'),
        meta: { title: '工单管理' }
      },
      {
        path: 'garment-schedule',
        name: 'GarmentSchedule',
        component: () => import('@/views/garment/GarmentScheduleView.vue'),
        meta: { title: '服装春夏排程' }
      },
      {
        path: 'scheduling',
        name: 'SchedulingBoard',
        component: () => import('@/views/scheduling/SchedulingBoardView.vue'),
        meta: { title: '通用生产排程' }
      },
      {
        path: 'mrp',
        name: 'MrpPlan',
        component: () => import('@/views/mrp/MrpView.vue'),
        meta: { title: 'MRP 物料需求计划' }
      },
      {
        path: 'plm-sync',
        name: 'PlmSyncManagement',
        component: () => import('@/views/scheduling/PlmSyncManagementView.vue'),
        meta: { title: 'PLM 同步管理', perm: 'mes:product:manage' }
      },
      {
        path: 'garment-team',
        name: 'GarmentTeam',
        component: () => import('@/views/garment/GarmentTeamView.vue'),
        meta: { title: '车间组管理' }
      },
      {
        path: 'oee',
        name: 'EquipmentOee',
        component: () => import('@/views/stats/OeeView.vue'),
        meta: { title: '设备 OEE 看板' }
      },
      // ── YE-34 盲盒采购询价：工作台 / 询价 / 模具 / 来料检验 / 供应商绩效 ──
      {
        path: 'buyer-workbench',
        name: 'BuyerWorkbench',
        component: () => import('@/views/workbench/BuyerWorkbenchView.vue'),
        meta: { title: '采购工作台' }
      },
      {
        path: 'mc-workbench',
        name: 'McWorkbench',
        component: () => import('@/views/workbench/McWorkbenchView.vue'),
        meta: { title: 'MC 物控工作台' }
      },
      {
        path: 'rfq',
        name: 'RfqList',
        component: () => import('@/views/rfq/RfqListView.vue'),
        meta: { title: '询价管理' }
      },
      {
        path: 'rfq/:id(\\d+)',
        name: 'RfqDetail',
        component: () => import('@/views/rfq/RfqDetailView.vue'),
        meta: { title: '询价单 · 比价定标' }
      },
      {
        path: 'tooling',
        name: 'ToolingList',
        component: () => import('@/views/tooling/ToolingListView.vue'),
        meta: { title: '模具台账' }
      },
      {
        path: 'iqc',
        name: 'IqcList',
        component: () => import('@/views/iqc/IqcListView.vue'),
        meta: { title: '来料检验' }
      },
      {
        path: 'supplier-scorecard',
        name: 'SupplierScorecard',
        component: () => import('@/views/supplier/SupplierScorecardView.vue'),
        meta: { title: '供应商绩效' }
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
    const { useMesPermsStore } = await import('@/store/modules/mesPerms')
    const store = useMesPermsStore()
    if (!store.loaded) await store.fetchPerms()
    if (!store.hasPerm(perm)) {
      next({ path: '/403', query: { perm, from: to.fullPath } })
      return
    }
  }
  next()
})

export default router
