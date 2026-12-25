<script setup lang="ts">
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { ChevronLeft, ChevronRight } from '@lucide/vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useMenuStore } from '@/store/modules/menu'
import { computed, ref, watch, onMounted } from 'vue'

const route = useRoute()
const router = useRouter()
const menuStore = useMenuStore()

onMounted(() => { menuStore.load() })

interface NavItem {
  label: string
  path: string
}
interface NavGroup {
  group: string
  items: NavItem[]
}

/**
 * 侧边栏菜单来自后端 /system/menu/my-routes（已按角色过滤）。
 * 顶层 M = 模块分组，其下 C = 页面；根级 C 归入「其他」。
 */
const groups = computed<NavGroup[]>(() => {
  const out: NavGroup[] = []
  const loose: NavItem[] = []

  for (const m of menuStore.routes) {
    if (m.menuType === 'M') {
      const items = (m.children ?? [])
        .filter(c => c.menuType === 'C')
        .map(c => ({ label: c.menuName, path: `/${m.path}/${c.path}` }))
      if (items.length) out.push({ group: m.menuName, items })
    } else if (m.menuType === 'C') {
      loose.push({ label: m.menuName, path: `/${m.path}` })
    }
  }

  if (loose.length) out.push({ group: '其他', items: loose })
  out.push({ group: '个人', items: [{ label: '个人中心', path: '/profile' }] })
  return out
})

function isActive(path: string) {
  return route.path === path || route.path.startsWith(path + '/')
}

const { registerMenus } = useWorkspaceTabs()
watch(groups, gs => registerMenus(gs.flatMap(g => g.items.map(i => ({ path: i.path, title: i.label, group: g.group })))), { immediate: true })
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
        <div class="text-[13px] font-semibold text-foreground truncate">用户中心</div>
        <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">UMC · UMC 菜单</div>
      </div>
      <button class="w-7 h-7 flex items-center justify-center rounded-[var(--radius)] text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" :title="collapsed ? '展开菜单' : '收起菜单'" @click="toggleCollapsed">
        <ChevronRight v-if="collapsed" :size="14" /><ChevronLeft v-else :size="14" />
      </button>
    </div>

    <!-- Nav groups -->
    <div :class="cn('flex-1 overflow-y-auto py-2 scrollbar-thin', collapsed ? 'px-1' : 'px-2')">
      <p v-if="menuStore.loading && !menuStore.loaded" class="px-2 py-2 text-[11px] text-muted-foreground">加载菜单…</p>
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
