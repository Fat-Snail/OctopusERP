<script setup lang="ts">
import { ref, computed, watch, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { ChevronLeft, ChevronRight } from '@lucide/vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useFinPermsStore } from '@/store/modules/finPerms'
import { getMyMenus, type MenuNode } from '@/api'

const route = useRoute()
const router = useRouter()
const permsStore = useFinPermsStore()

const remoteNodes = ref<MenuNode[]>([])
const menuSource = ref<'umc' | 'local' | 'anonymous' | 'unknown'>('unknown')

onMounted(async () => {
  permsStore.fetchPerms()
  try {
    const result = await getMyMenus()
    remoteNodes.value = result.menus
    menuSource.value = result.source
  } catch {
    remoteNodes.value = []
    menuSource.value = 'local'
  }
})

interface NavItem {
  label: string
  path: string
  /** 需要的权限码；留空表示登录即可见 */
  perm?: string
}
interface NavGroup {
  group: string
  items: NavItem[]
}

const localGroups: NavGroup[] = [
  {
    group: '总览',
    items: [{ label: '财务概览', path: '/home' }],
  },
  {
    group: '账务',
    items: [
      { label: '凭证管理', path: '/vouchers', perm: 'fin:voucher:read' },
      { label: '会计科目', path: '/accounts', perm: 'fin:account:read' },
    ],
  },
  {
    group: '往来',
    items: [{ label: '应收应付', path: '/ar-ap', perm: 'fin:ar:read' }],
  },
  {
    group: '期末',
    items: [
      { label: '会计期间', path: '/periods', perm: 'fin:period:read' },
      { label: '财务报表', path: '/reports', perm: 'fin:report:read' },
    ],
  },
]

// 逐项按后端下发的权限过滤；整组为空则不显示。
// 权限码与控制器 [RequirePermission] 一一对应，避免「前端藏了、后端没拦」。
/** 把 UMC 扁平节点转成侧边栏分组；权限码仍由后端 my-perms 二次门禁 */
function groupsFromRemote(nodes: MenuNode[]): NavGroup[] {
  const rootIds = new Set(nodes.filter(n => n.parentId === 0 && n.menuType === 'M').map(n => n.menuId))
  const groupNodes = nodes.filter(n => rootIds.has(n.parentId) && n.menuType === 'M')
  return groupNodes.map(g => ({
    group: g.menuName,
    items: nodes
      .filter(n => n.parentId === g.menuId && n.menuType === 'C')
      .sort((a, b) => a.orderNum - b.orderNum)
      .map(n => ({ label: n.menuName, path: n.path })),
  })).filter(g => g.items.length > 0)
}

// 逐项按后端下发的权限过滤；整组为空则不显示。
// 权限码与控制器 [RequirePermission] 一一对应，避免「前端藏了、后端没拦」。
const groups = computed(() =>
  (menuSource.value === 'umc' ? groupsFromRemote(remoteNodes.value)
    : menuSource.value === 'local' ? localGroups : [])
    .map(g => ({ ...g, items: g.items.filter(i => !i.perm || permsStore.hasPerm(i.perm)) }))
    .filter(g => g.items.length > 0),
)

const { registerMenus } = useWorkspaceTabs()
watch(groups, gs => registerMenus(gs.flatMap(g => g.items.map(i => ({ path: i.path, title: i.label, group: g.group })))), { immediate: true })

function isActive(path: string) {
  return route.path === path || route.path.startsWith(path + '/')
}

const collapsed = ref(localStorage.getItem('octopus:menu-collapsed') === '1')
function toggleCollapsed() {
  collapsed.value = !collapsed.value
  localStorage.setItem('octopus:menu-collapsed', collapsed.value ? '1' : '0')
}
</script>

<template>
  <nav :class="cn('shrink-0 bg-card border-r border-border flex flex-col transition-[width]', collapsed ? 'w-[52px]' : 'w-[200px]')">
    <!-- Module header -->
    <div :class="cn('pt-3.5 pb-2.5 border-b border-border shrink-0 flex items-center', collapsed ? 'flex-col gap-1 px-1' : 'justify-between px-3.5')">
      <div v-if="!collapsed" class="min-w-0">
        <div class="text-[13px] font-semibold text-foreground truncate">FIN 财务管理</div>
        <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">FIN · UMC 菜单</div>
      </div>
      <button class="w-7 h-7 flex items-center justify-center rounded-[var(--radius)] text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" :title="collapsed ? '展开菜单' : '收起菜单'" @click="toggleCollapsed">
        <ChevronRight v-if="collapsed" :size="14" /><ChevronLeft v-else :size="14" />
      </button>
    </div>

    <!-- Nav groups -->
    <div :class="cn('flex-1 overflow-y-auto py-2 scrollbar-thin', collapsed ? 'px-1' : 'px-2')">
      <div v-for="grp in groups" :key="grp.group" class="mb-3">
        <div v-if="!collapsed" class="text-[10px] uppercase tracking-[0.06em] font-medium text-muted-foreground px-2 py-1.5">
          {{ grp.group }}
        </div>
        <button
          v-for="item in grp.items"
          :key="item.path"
          :class="cn(
            'w-full flex items-center justify-center gap-2 h-[var(--row-h)] rounded-[var(--radius)] text-[12px] transition-colors cursor-pointer border-0 text-left',
            collapsed ? 'px-0' : 'px-2',
            isActive(item.path)
              ? 'bg-primary-soft text-primary-soft-fg font-medium'
              : 'text-muted-foreground hover:bg-muted hover:text-foreground'
          )"
          @click="router.push(item.path)"
        >
          <span :class="collapsed ? 'truncate' : 'flex-1 truncate'" :title="item.label">{{ collapsed ? item.label.slice(0, 2) : item.label }}</span>
        </button>
      </div>
    </div>
  </nav>
</template>
