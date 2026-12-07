<script setup lang="ts">
import { useRoute, useRouter } from 'vue-router'
import { cn } from '@/lib/utils'
import { useMenuStore } from '@/store/modules/menu'
import { computed, onMounted } from 'vue'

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
</script>

<template>
  <nav class="w-[200px] shrink-0 bg-card border-r border-border flex flex-col">
    <!-- Module header -->
    <div class="px-3.5 pt-3.5 pb-2.5 border-b border-border shrink-0">
      <div class="text-[13px] font-semibold text-foreground">用户中心</div>
      <div class="text-[10.5px] text-muted-foreground font-mono tracking-[0.04em] mt-0.5">UMC</div>
    </div>

    <!-- Nav groups -->
    <div class="flex-1 overflow-y-auto py-2 px-2 scrollbar-thin">
      <p v-if="menuStore.loading && !menuStore.loaded" class="px-2 py-2 text-[11px] text-muted-foreground">加载菜单…</p>
      <div v-for="grp in groups" :key="grp.group" class="mb-3">
        <div class="text-[10px] uppercase tracking-[0.06em] font-medium text-muted-foreground px-2 py-1.5">
          {{ grp.group }}
        </div>
        <button
          v-for="item in grp.items"
          :key="item.path"
          :class="cn(
            'w-full flex items-center gap-2 px-2 h-[var(--row-h)] rounded-[var(--radius)] text-[12px] transition-colors cursor-pointer border-0 text-left',
            isActive(item.path)
              ? 'bg-primary-soft text-primary-soft-fg font-medium'
              : 'text-muted-foreground hover:bg-muted hover:text-foreground'
          )"
          @click="router.push(item.path)"
        >
          <span class="flex-1 truncate">{{ item.label }}</span>
        </button>
      </div>
    </div>
  </nav>
</template>
