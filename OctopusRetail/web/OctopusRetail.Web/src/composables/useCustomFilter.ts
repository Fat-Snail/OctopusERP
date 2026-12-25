import { computed, ref, watch } from 'vue'
import {
  createViewStore,
  isCompleteRule,
  type FilterGroup,
  type SavedView,
  type ViewStore,
} from '@/lib/filterRules'
import { useWorkspaceStore } from '@/stores/workspace'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useToast } from '@/composables/useToast'

export interface CustomFilterOptions {
  pageKey: string
  /** 页签状态圆点对应的路由；不传则不标脏 */
  tabPath?: string
  /** 视图/规则变化后重新拉取列表 */
  onChanged: () => void
}

export function useCustomFilter(options: CustomFilterOptions) {
  const workspace = useWorkspaceStore()
  const { markDirty } = useWorkspaceTabs()
  const { toast } = useToast()

  // 视图按 Keycloak 身份 sub + 当前租户隔离，避免跨账号/跨租户串视图。
  const userKey = `${workspace.identity?.sub ?? ''}:${workspace.activeTenantId ?? ''}`
  const store: ViewStore = createViewStore(localStorage, userKey)
  const group = ref<FilterGroup>({ logic: 'AND', rules: [] })
  const views = ref<SavedView[]>([])
  const activeViewId = ref('all')
  const drawerOpen = ref(false)

  const activeRules = computed(() => group.value.rules.filter(isCompleteRule))
  const rulesParam = computed(() => activeRules.value.length ? JSON.stringify(group.value) : undefined)

  function refreshViews() {
    views.value = store.load(options.pageKey, 'personal')
  }

  function apply(next: FilterGroup, viewId = 'custom') {
    group.value = next
    activeViewId.value = viewId
    options.onChanged()
  }

  function selectView(view: SavedView) {
    apply({ logic: view.group.logic, rules: view.group.rules.map(r => ({ ...r })) }, view.id)
    toast(`已套用视图「${view.name}」`)
  }

  function removeRule(id: string) {
    apply({ ...group.value, rules: group.value.rules.filter(r => r.id !== id) }, 'custom')
  }

  function reset() {
    apply({ logic: 'AND', rules: [] }, 'all')
    toast('已重置全部筛选条件')
  }

  watch(activeRules, rules => {
    if (options.tabPath) markDirty(options.tabPath, rules.length > 0)
  }, { immediate: true })

  refreshViews()

  return {
    pageKey: options.pageKey,
    store, group, views, activeViewId, drawerOpen, activeRules, rulesParam,
    refreshViews, apply, selectView, removeRule, reset,
  }
}

export type CustomFilterState = ReturnType<typeof useCustomFilter>
