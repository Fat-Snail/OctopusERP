<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Search, Bell, Sun, Moon, Rows3, Building2 } from '@lucide/vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { usePreferences } from '@/composables/usePreferences'
import UserMenu from '@/components/app/UserMenu.vue'
import { useUserStore } from '@/store/modules/user'

const route = useRoute()
const router = useRouter()
const userStore = useUserStore()
const { metaOf } = useWorkspaceTabs()
const { theme, density, toggleTheme, toggleDensity } = usePreferences()

const breadcrumbs = computed(() => {
  const title = route.meta['title'] as string | undefined
  if (!title) return ['用户中心']
  const group = metaOf(route.path)?.group
  return group ? ['用户中心', group, title] : ['用户中心', title]
})

const densityLabel = computed(() => density.value === 'compact' ? '紧凑' : density.value === 'comfy' ? '宽松' : '标准')

onMounted(() => { void userStore.fetchMe() })

async function handleLogout() {
  // 后端不可达/卡住时也必须能"退出"：加超时兜底，无论如何都跳登录页。
  // 历史事故：UMC 被后台任务搞停时 /account/logout 永远不返回，
  // 这里 await 卡死 → 点退出毫无反应。
  try {
    await Promise.race([
      userStore.logout(),
      new Promise((resolve) => setTimeout(resolve, 3000)),
    ])
  } catch {
    // 忽略：本地状态在下方 finally 里强制清空
  } finally {
    // 关键：超时兜底分支触发时 logout() 可能仍在 pending，本地 userInfo 尚未清空。
    // 若不在此处同步清掉，路由守卫会认为「已登录访问 /login」并把页面弹回工作台，
    // 表现为「点退出毫无反应」。clearSession 幂等，正常登出时重复调用无副作用。
    userStore.clearSession()
    router.push('/login')
  }
}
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

    <!-- 当前租户（只读：来自 UMC 自身部门树，不可前端切换） -->
    <div
      class="h-7 px-2.5 flex items-center gap-1.5 rounded-[var(--radius)] border border-border bg-subtle text-[11px] text-muted-foreground"
      :title="`当前租户：${userStore.userInfo?.tenant || '未知租户'}${userStore.userInfo?.dept ? ' · ' + userStore.userInfo.dept : ''}${userStore.userInfo?.scopeLabel ? ' · ' + userStore.userInfo.scopeLabel : ''}`"
    >
      <Building2 :size="13" class="shrink-0 text-primary" />
      <span class="max-w-[140px] truncate text-foreground">{{ userStore.userInfo?.tenant || '未知租户' }}</span>
    </div>

    <!-- Search -->
    <div class="flex items-center gap-1.5 h-7 px-2.5 bg-muted rounded-[var(--radius)] w-[240px] text-[12px] text-muted-foreground cursor-text">
      <Search :size="13" class="shrink-0" />
      <span class="flex-1">搜索...</span>
      <kbd class="font-mono text-[10px] px-1 py-0 rounded border border-border-strong bg-subtle text-muted-foreground">⌘K</kbd>
    </div>

    <!-- Theme / density toggles -->
    <button
      class="w-8 h-8 flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0 bg-transparent"
      :title="theme === 'dark' ? '切换浅色' : '切换深色'"
      @click="toggleTheme"
    >
      <Sun v-if="theme === 'dark'" :size="15" /><Moon v-else :size="15" />
    </button>
    <button
      class="h-8 px-2 flex items-center gap-1 text-[11px] text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0 bg-transparent"
      :title="`表格密度：${densityLabel}（点击切换）`"
      @click="toggleDensity"
    >
      <Rows3 :size="14" /><span>{{ densityLabel }}</span>
    </button>

    <!-- Notification bell -->
    <button
      class="relative w-8 h-8 flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0"
      title="通知"
    >
      <Bell :size="16" />
    </button>

    <!-- 用户菜单：头像可点，展开显示昵称/邮箱 + 个人资料 + 退出 -->
    <UserMenu
      :name="userStore.userInfo?.nickName || userStore.userInfo?.userName"
      :email="userStore.userInfo?.email ?? undefined"
      :avatar="userStore.userInfo?.avatar"
      :tenant="userStore.userInfo?.tenant ?? undefined"
      :dept="userStore.userInfo?.dept ?? undefined"
      :scope-label="userStore.userInfo?.scopeLabel ?? undefined"
      profile-name="Profile"
      @logout="handleLogout"
    />
  </header>
</template>
