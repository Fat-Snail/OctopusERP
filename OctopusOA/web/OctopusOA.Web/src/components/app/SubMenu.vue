<script setup lang="ts">
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { ChevronLeft, ChevronRight } from '@lucide/vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useOaUserStore } from '@/store/modules/oaUser'
import { getMyMenus, type MenuNode } from '@/api/oa/user'
import { ref, computed, watch, onMounted } from 'vue'

const props = defineProps<{
  pendingCount?: number
  unreadNoticeCount?: number
}>()

const route = useRoute()
const router = useRouter()
const oaUserStore = useOaUserStore()

interface NavItem {
  label: string
  path: string
  badge?: number
  /** 需要的权限码；缺省表示所有登录用户可见 */
  perm?: string
}
interface NavGroup {
  group: string
  items: NavItem[]
}

const remoteNodes = ref<MenuNode[]>([])
const menuSource = ref<'umc' | 'local' | 'anonymous' | 'unknown'>('unknown')

onMounted(async () => {
  try {
    const result = await getMyMenus()
    remoteNodes.value = result.menus
    menuSource.value = result.source
  } catch {
    remoteNodes.value = []
    menuSource.value = 'local'
  }
})

/** 把 UMC 扁平节点转成侧边栏分组；badge 与 perm 从本地清单按路径回填 */
function groupsFromRemote(nodes: MenuNode[], local: NavGroup[]): NavGroup[] {
  const rootIds = new Set(nodes.filter(n => n.parentId === 0 && n.menuType === 'M').map(n => n.menuId))
  const groupNodes = nodes.filter(n => rootIds.has(n.parentId) && n.menuType === 'M')
  const localByPath = new Map(local.flatMap(g => g.items).map(i => [i.path, i]))
  return groupNodes.map(g => ({
    group: g.menuName,
    items: nodes
      .filter(n => n.parentId === g.menuId && n.menuType === 'C')
      .sort((a, b) => a.orderNum - b.orderNum)
      .map(n => {
        const extra = localByPath.get(n.path)
        return { label: n.menuName, path: n.path, ...(extra?.perm ? { perm: extra.perm } : {}),
                 ...(extra?.badge !== undefined ? { badge: extra.badge } : {}) }
      }),
  })).filter(g => g.items.length > 0)
}

const groups = computed<NavGroup[]>(() => {
  const localGroups: NavGroup[] = [
  {
    group: '工作',
    items: [
      { label: '首页', path: '/home' },
      { label: '待我审批', path: '/approval/pending', badge: props.pendingCount },
      { label: '我的申请', path: '/approval/mine' },
      { label: '发起申请', path: '/approval/apply' },
    ],
  },
  {
    group: '审批中心',
    items: [
      { label: '待我处理', path: '/flow/pending' },
      { label: '发起流程', path: '/flow/apply' },
      { label: '我的申请', path: '/flow/mine' },
    ],
  },
  {
    group: '应用',
    items: [
      { label: '公告中心', path: '/notice/list', badge: props.unreadNoticeCount },
      { label: '通讯录', path: '/contact' },
      { label: '我的考勤', path: '/attendance/mine' },
      { label: '会议室预订', path: '/meeting/calendar' },
      { label: '我的预订', path: '/meeting/mine' },
    ],
  },
    {
      group: '管理',
      items: [
        { label: '流程模板', path: '/approval/template', perm: 'oa:template:edit' },
        { label: '流程定义', path: '/flow/definitions', perm: 'oa:flow:design' },
        { label: '全部审批', path: '/approval/all', perm: 'oa:approval:all' },
        { label: '考勤统计', path: '/attendance/stats', perm: 'oa:attendance:stats' },
        { label: '班次管理', path: '/attendance/shift', perm: 'oa:attendance:rule' },
        { label: '考勤规则', path: '/attendance/rule', perm: 'oa:attendance:rule' },
        { label: '会议室管理', path: '/meeting/room', perm: 'oa:meeting:room' },
        { label: '职员管理', path: '/employee/list', perm: 'oa:employee:read' },
        { label: '用户管理', path: '/admin/user', perm: 'oa:user:role' },
      ],
    },
    {
      group: '个人',
      items: [
        { label: '个人中心', path: '/profile' },
      ],
    },
  ]

  const raw: NavGroup[] = menuSource.value === 'umc'
    ? groupsFromRemote(remoteNodes.value, localGroups)
    : menuSource.value === 'local' ? localGroups : []

  // 逐项按后端下发的权限过滤；整组为空则不显示。
  // 权限码与后端 [HasOaPermission] 一一对应，避免「前端藏了、后端没拦」。
  return raw
    .map(g => ({ ...g, items: g.items.filter(i => !i.perm || oaUserStore.hasPerm(i.perm)) }))
    .filter(g => g.items.length > 0)
})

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
        <div class="text-[13px] font-semibold text-foreground truncate">OA 协同</div>
        <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">OA · UMC 菜单</div>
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
          <span
            v-if="item.badge && item.badge > 0"
            class="bg-primary text-primary-foreground text-[10px] font-semibold px-1.5 py-0 rounded-full leading-[1.6] min-w-[18px] text-center"
          >
            {{ item.badge > 99 ? '99+' : item.badge }}
          </span>
        </button>
      </div>
    </div>
  </nav>
</template>
