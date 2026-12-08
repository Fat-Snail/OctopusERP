import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { getMyRoutes } from '@/api/system/menu'
import type { MenuResponse } from '@/api/system/types'

/**
 * 当前用户可见菜单。
 *
 * 由后端 `GET /api/system/menu/my-routes` 按角色过滤后返回——前端不再写死菜单，
 * 「谁能看到哪些页面」以后端为准。侧边栏渲染与路由权限守卫都依赖这里。
 */
export const useMenuStore = defineStore('menu', () => {
  const routes = ref<MenuResponse[]>([])
  const loaded = ref(false)
  const loading = ref(false)
  /** 当前菜单属于哪个用户。切账号后必须失效旧菜单，否则侧边栏会残留上一个用户的菜单 */
  const ownerId = ref<string | null>(null)

  /** 收集所有可跳转页面（C 类型）的完整路径，如 system/user → /system/user */
  function collectPaths(nodes: MenuResponse[], base = ''): string[] {
    const out: string[] = []
    for (const n of nodes) {
      const full = base ? `${base}/${n.path}` : `/${n.path}`
      if (n.menuType === 'C') out.push(full)
      if (n.children?.length) out.push(...collectPaths(n.children, full))
    }
    return out
  }

  const visiblePaths = computed(() => collectPaths(routes.value))

  /** 第一个可访问页面：登录后 / 无权访问时跳这里 */
  const firstPath = computed(() => visiblePaths.value[0] ?? '/profile')

  async function load(force = false): Promise<void> {
    if (loaded.value && !force) return
    loading.value = true
    try {
      routes.value = await getMyRoutes()
      loaded.value = true
    } finally {
      loading.value = false
    }
  }

  /**
   * 确保菜单属于当前用户：用户 ID 变化（切账号）时强制重载。
   * 守卫在每次导航调用它，替代「仅 loaded=true 才跳过」的旧逻辑——
   * 旧逻辑在退出后换账号登录时会残留上一个用户的菜单，必须刷新才失效。
   */
  async function ensureForUser(userId: string | number, force = false): Promise<void> {
    const id = String(userId)
    if (loaded.value && ownerId.value === id && !force) return
    reset()
    await load(true)
    if (loaded.value) ownerId.value = id
  }

  function reset(): void {
    routes.value = []
    loaded.value = false
    ownerId.value = null
  }

  /** 当前用户是否可见某个页面路径（如 /system/user） */
  function canVisit(path: string): boolean {
    return visiblePaths.value.includes(path)
  }

  return { routes, loaded, loading, ownerId, visiblePaths, firstPath, load, ensureForUser, reset, canVisit }
})