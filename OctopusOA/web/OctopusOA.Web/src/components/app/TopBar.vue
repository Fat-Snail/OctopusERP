<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { useRoute } from 'vue-router'
import { Search, Bell, Sun, Moon, Rows3, Building2 } from '@lucide/vue'
import UserMenu from '@/components/app/UserMenu.vue'
import { useUserStore } from '@/store/modules/user'
import { oidcService } from '@/services/oidcService'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { usePreferences } from '@/composables/usePreferences'

defineProps<{ unreadCount?: number }>()

const route = useRoute()
const userStore = useUserStore()
const { metaOf } = useWorkspaceTabs()
const { theme, density, toggleTheme, toggleDensity } = usePreferences()

const breadcrumbs = computed(() => {
  const title = route.meta['title'] as string | undefined
  if (!title) return ['OA 协同']
  const group = metaOf(route.path)?.group
  return group ? ['OA 协同', group, title] : ['OA 协同', title]
})

const densityLabel = computed(() =>
  density.value === 'compact' ? '紧凑' : density.value === 'comfy' ? '宽松' : '标准'
)

function handleLogout() {
  oidcService.logout()
}

onMounted(() => { void userStore.fetchMe() })
</script>

<template>
  <header class="h-12 shrink-0 bg-card border-b border-border flex items-center px-4 gap-3">
    <!-- Breadcrumb -->
    <div class="flex items-center gap-1.5 text-[12px] text-muted-foreground">
      <template v-for="(crumb, i) in breadcrumbs" :key="i">
        <span :class="i === breadcrumbs.length - 1 ? 'text-foreground font-medium' : ''">{{ crumb }}</span>
        <span v-if="i < breadcrumbs.length - 1" class="text-[10px]">›</span>
      </template>
    </div>

    <div class="flex-1" />

    <!-- 当前租户（只读：来自 UMC 身份，不可前端切换） -->
    <div
      class="h-7 px-2.5 flex items-center gap-1.5 rounded-[var(--radius)] border border-border bg-subtle text-[11px] text-muted-foreground"
      :title="`当前租户：${userStore.tenant || '未知租户'}${userStore.dept ? ' · ' + userStore.dept : ''}${userStore.scopeLabel ? ' · ' + userStore.scopeLabel : ''}（由 UMC 身份上下文决定）`"
    >
      <Building2 :size="13" class="shrink-0 text-primary" />
      <span class="max-w-[140px] truncate text-foreground">{{ userStore.tenant || '未知租户' }}</span>
    </div>

    <!-- Search -->
    <div class="flex items-center gap-1.5 h-7 px-2.5 bg-muted rounded-[var(--radius)] w-[240px] text-[12px] text-muted-foreground cursor-text">
      <Search :size="13" class="shrink-0" />
      <span class="flex-1">搜索...</span>
      <kbd class="font-mono text-[10px] px-1 py-0 rounded border border-border bg-subtle text-muted-foreground">⌘K</kbd>
    </div>

    <!-- Theme / density toggles -->
    <button
      class="w-8 h-8 flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0 bg-transparent"
      :title="theme === 'dark' ? '切换浅色' : '切换深色'"
      @click="toggleTheme"
    >
      <Sun v-if="theme === 'dark'" :size="15" />
      <Moon v-else :size="15" />
    </button>
    <button
      class="h-8 px-2 flex items-center gap-1 text-[11px] text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0 bg-transparent"
      :title="`表格密度：${densityLabel}（点击切换）`"
      @click="toggleDensity"
    >
      <Rows3 :size="14" />
      <span>{{ densityLabel }}</span>
    </button>

    <!-- Notification bell -->
    <button
      class="relative w-8 h-8 flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0"
      title="通知"
    >
      <Bell :size="16" />
      <span
        v-if="unreadCount && unreadCount > 0"
        class="absolute top-1 right-1 bg-danger text-white text-[9px] font-semibold px-1 py-0 rounded-full min-w-[14px] text-center leading-[1.4]"
      >{{ unreadCount > 99 ? '99+' : unreadCount }}</span>
    </button>

    <!-- 用户菜单：头像可点，展开显示昵称/邮箱 + 当前租户/部门/数据范围 + 权限 + 退出 -->
    <UserMenu
      :name="userStore.userName"
      :email="userStore.email"
      :tenant="userStore.tenant"
      :dept="userStore.dept"
      :scope-label="userStore.scopeLabel"
      profile-name="Profile"
      @logout="handleLogout"
    />
  </header>
</template>
