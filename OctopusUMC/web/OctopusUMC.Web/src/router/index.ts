import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import { useUserStore } from '@/store/modules/user'
import { useMenuStore } from '@/store/modules/menu'
import { useTabsStore } from '@/store/modules/tabs'

const routes: RouteRecordRaw[] = [
  {
    path: '/login',
    name: 'Login',
    component: () => import('@/views/login/index.vue'),
    meta: { requiresAuth: false }
  },
  {
    path: '/',
    component: () => import('@/layouts/index.vue'),
    meta: { requiresAuth: true },
    redirect: '/dashboard/workbench',
    children: [
      {
        path: 'dashboard/workbench',
        name: 'Workbench',
        component: () => import('@/views/dashboard/workbench/index.vue'),
        meta: { title: '工作台首页' }
      },
      {
        path: 'dashboard/analysis',
        name: 'Analysis',
        component: () => import('@/views/dashboard/analysis/index.vue'),
        meta: { title: '数据分析' }
      },
      {
        path: 'dashboard/statistics',
        name: 'Statistics',
        component: () => import('@/views/dashboard/statistics/index.vue'),
        meta: { title: '统计报表' }
      },
      {
        path: 'system/user',
        name: 'SystemUser',
        component: () => import('@/views/system/user/index.vue'),
        meta: { title: '用户管理' }
      },
      {
        path: 'system/dept',
        name: 'SystemDept',
        component: () => import('@/views/system/dept/index.vue'),
        meta: { title: '机构管理' }
      },
      {
        path: 'system/post',
        name: 'SystemPost',
        component: () => import('@/views/system/post/index.vue'),
        meta: { title: '职位管理' }
      },
      {
        path: 'system/menu',
        name: 'SystemMenu',
        component: () => import('@/views/system/menu/index.vue'),
        meta: { title: '菜单管理' }
      },
      {
        path: 'system/role',
        name: 'SystemRole',
        component: () => import('@/views/system/role/index.vue'),
        meta: { title: '角色管理' }
      },
      {
        path: 'system/dict',
        name: 'SystemDict',
        component: () => import('@/views/system/dict/index.vue'),
        meta: { title: '字典管理' }
      },
      {
        path: 'monitor/online',
        name: 'MonitorOnline',
        component: () => import('@/views/monitor/online/index.vue'),
        meta: { title: '在线用户' }
      },
      {
        path: 'monitor/server',
        name: 'MonitorServer',
        component: () => import('@/views/monitor/server/index.vue'),
        meta: { title: '服务监控' }
      },
      {
        path: 'monitor/operlog',
        name: 'MonitorOperlog',
        component: () => import('@/views/monitor/operlog/index.vue'),
        meta: { title: '操作日志' }
      },
      {
        path: 'monitor/logininfor',
        name: 'MonitorLogininfor',
        component: () => import('@/views/monitor/logininfor/index.vue'),
        meta: { title: '访问日志' }
      },
      {
        path: 'tool/notice',
        name: 'ToolNotice',
        component: () => import('@/views/tool/notice/index.vue'),
        meta: { title: '公告管理' }
      },
      {
        path: 'tool/file',
        name: 'ToolFile',
        component: () => import('@/views/tool/file/index.vue'),
        meta: { title: '文件管理' }
      },
      {
        path: 'tool/job',
        name: 'ToolJob',
        component: () => import('@/views/tool/job/index.vue'),
        meta: { title: '任务调度' }
      },
      {
        path: 'tool/config',
        name: 'ToolConfig',
        component: () => import('@/views/tool/config/index.vue'),
        meta: { title: '系统配置' }
      },
      {
        path: 'tool/mail',
        name: 'ToolMail',
        component: () => import('@/views/tool/mail/index.vue'),
        meta: { title: '邮件短信' }
      },
      {
        path: 'tool/client',
        name: 'ToolClient',
        component: () => import('@/views/tool/client/index.vue'),
        meta: { title: '接入应用' }
      },
      {
        path: 'profile',
        name: 'Profile',
        component: () => import('@/views/profile/index.vue'),
        meta: { title: '个人中心' }
      }
    ]
  },
  // ── H5 mobile routes (TabBar layout) ──
  {
    path: '/h5',
    component: () => import('@/layouts/H5Layout.vue'),
    meta: { requiresAuth: true },
    redirect: '/h5/home',
    children: [
      {
        path: 'home',
        name: 'H5Home',
        component: () => import('@/views/h5/home/index.vue'),
      },
      {
        path: 'profile',
        name: 'H5Profile',
        component: () => import('@/views/h5/profile/index.vue'),
      },
    ]
  },
  // Full-screen page outside the TabBar layout
  {
    path: '/h5/profile/pwd',
    name: 'H5ProfilePwd',
    component: () => import('@/views/h5/profile/pwd/index.vue'),
    meta: { requiresAuth: true }
  },
  {
    path: '/:pathMatch(.*)*',
    redirect: '/dashboard/workbench'
  }
]

const router = createRouter({
  history: createWebHistory(),
  routes
})

// UMC owns /h5/home, /h5/profile, /h5/profile/pwd — everything else belongs to OA H5
const UMC_H5_PATHS = ['/h5/home', '/h5/profile', '/h5/profile/pwd']
const OA_H5_BASE = 'http://localhost:5174'
const isMobile = () => window.matchMedia('(max-width: 767px)').matches

router.beforeEach(async (to, _from) => {
  const mobile = isMobile()

  // Redirect non-profile H5 paths to OA's H5 frontend
  if (to.path.startsWith('/h5/') && !UMC_H5_PATHS.some(p => to.path === p || to.path.startsWith(p + '/'))) {
    const search = to.fullPath.includes('?') ? to.fullPath.slice(to.fullPath.indexOf('?')) : ''
    window.location.href = `${OA_H5_BASE}${to.path}${search}`
    // Redirect to /login so Vue renders something while the browser navigates away
    // (avoids blank page if the browser can't reach OA)
    return '/login'
  }

  const userStore = useUserStore()
  const menuStore = useMenuStore()
  if (to.meta['requiresAuth'] === false) {
    if (userStore.isLoggedIn && to.path === '/login') {
      return mobile ? '/h5/home' : '/dashboard/workbench'
    }
    return true
  }

  if (!userStore.isLoggedIn) {
    menuStore.reset()
    return { path: '/login', query: { redirect: to.fullPath } }
  }

  // Mobile visiting desktop admin routes → H5 hub
  if (mobile && !to.path.startsWith('/h5/')) {
    return '/h5/home'
  }

  // 拉一次「我的菜单」（按角色过滤），用于页面级越权拦截。
  // 关键：按当前用户 ID 归属缓存。退出后换账号登录时 userId 变化，ensureForUser 会
  // 强制丢弃旧菜单重载——否则侧边栏会残留上一个用户的菜单，直到手动刷新才失效。
  // 接口偶发失败（超时/500/Cookie 竞态）时重试一次，避免合法用户被误判。
  const currentUserId = userStore.userInfo!.userId
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      await menuStore.ensureForUser(currentUserId)
      break
    } catch {
      // 加载失败不在此处下结论，重试后仍失败则放行：
      // 真正的安全边界是后端接口的权限校验（HasPermission），前端守卫只是体验层。
      if (attempt === 0) await new Promise(r => setTimeout(r, 250))
    }
  }

  // 页面级门禁：菜单里没有的页面不得直接通过 URL 进入（防「知道路径就能进」）。
  // 关键：只在菜单「确实加载成功」后才拦截。
  // 不能把「加载失败」当成「无权限」——否则后端一抖动，合法用户就被踢到个人中心、
  // 侧边栏也只剩「用户中心」（实测复现过）。无权限用户即使放行，其数据接口仍会被后端 403。
  if (!to.path.startsWith('/h5/') && to.path !== '/profile' && to.path !== '/login') {
    if (menuStore.loaded && !menuStore.canVisit(to.path)) {
      const fallback = menuStore.firstPath
      if (fallback && fallback !== to.path) return fallback
      return '/profile'
    }
  }

  return true
})

router.afterEach((to) => {
  const title = to.meta['title'] as string | undefined
  if (title && to.meta['requiresAuth'] !== false) {
    const tabsStore = useTabsStore()
    tabsStore.openTab(to.path, title)
  }
})

export default router
