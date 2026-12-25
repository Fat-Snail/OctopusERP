import { computed, reactive, ref } from 'vue'

export interface WorkspaceTab {
  path: string
  title: string
  closable: boolean
}

export interface WorkspaceMenuMeta {
  title: string
  group: string
}

const HOME_PATH = '/plm/product'
const HOME_TITLE = '商品列表'

const MAX_TABS = 12

const menuMeta = reactive<Record<string, WorkspaceMenuMeta>>({})
const dirtyPaths = reactive<Record<string, boolean>>({})
const currentRoutePath = ref(HOME_PATH)

const state = reactive<{
  tabs: WorkspaceTab[]
  activePath: string
}>({
  tabs: [{ path: HOME_PATH, title: HOME_TITLE, closable: false }],
  activePath: HOME_PATH,
})

/** 详情页 /quote/1 映射回所属菜单路径 /quote；非菜单路径返回 null */
function resolveMenuPath(path: string): string | null {
  if (path === HOME_PATH || menuMeta[path]) return path
  const parent = Object.keys(menuMeta)
    .filter(k => path.startsWith(k + '/'))
    .sort((a, b) => b.length - a.length)[0]
  return parent ?? null
}

function ensureTab(path: string, title?: string) {
  const resolved = title || menuMeta[path]?.title || path.split('/').pop() || '页面'
  if (!state.tabs.some(t => t.path === path)) {
    state.tabs.push({ path, title: resolved, closable: path !== HOME_PATH })
    if (state.tabs.length > MAX_TABS) {
      const idx = state.tabs.findIndex(t => t.closable && t.path !== state.activePath)
      if (idx >= 0) state.tabs.splice(idx, 1)
    }
  } else {
    const tab = state.tabs.find(t => t.path === path)
    if (tab && (title || menuMeta[path]) && tab.title !== resolved) tab.title = resolved
  }
}

function syncFromRoute(path: string, title?: string) {
  currentRoutePath.value = path
  const menuPath = resolveMenuPath(path)
  if (!menuPath) return
  state.activePath = menuPath
  ensureTab(menuPath, path === menuPath ? title : undefined)
}

function registerMenus(entries: { path: string; title: string; group: string }[]) {
  for (const e of entries) {
    menuMeta[e.path] = { title: e.title, group: e.group }
    const tab = state.tabs.find(t => t.path === e.path)
    if (tab) tab.title = e.title
  }
  const mapped = resolveMenuPath(currentRoutePath.value)
  if (mapped) {
    state.activePath = mapped
    ensureTab(mapped)
  }
}

function metaOf(path: string): WorkspaceMenuMeta | undefined {
  return menuMeta[path]
}

function markDirty(path: string, dirty: boolean) {
  if (dirty) dirtyPaths[path] = true
  else delete dirtyPaths[path]
}

function remove(path: string) {
  const idx = state.tabs.findIndex(t => t.path === path)
  if (idx < 0 || !state.tabs[idx]?.closable) return null
  state.tabs.splice(idx, 1)
  markDirty(path, false)
  if (state.activePath !== path) return null
  const next = state.tabs[Math.min(idx, state.tabs.length - 1)]
  state.activePath = next?.path ?? HOME_PATH
  return state.activePath
}

function removeOthers(path: string) {
  for (const t of state.tabs) if (t.path !== path && t.closable) markDirty(t.path, false)
  state.tabs = state.tabs.filter(t => t.path === path || !t.closable)
  state.activePath = path
}

function removeRight(path: string) {
  const idx = state.tabs.findIndex(t => t.path === path)
  if (idx < 0) return
  for (const t of state.tabs.slice(idx + 1)) if (t.closable) markDirty(t.path, false)
  state.tabs = state.tabs.filter((_, i) => i <= idx || !state.tabs[i]?.closable)
}

function removeAll() {
  for (const t of state.tabs) if (t.closable) markDirty(t.path, false)
  state.tabs = state.tabs.filter(t => !t.closable)
  state.activePath = HOME_PATH
}

export function useWorkspaceTabs() {
  return {
    tabs: computed(() => state.tabs),
    activePath: computed(() => state.activePath),
    dirtyPaths: computed(() => dirtyPaths),
    syncFromRoute,
    registerMenus,
    metaOf,
    markDirty,
    remove,
    removeOthers,
    removeRight,
    removeAll,
  }
}
