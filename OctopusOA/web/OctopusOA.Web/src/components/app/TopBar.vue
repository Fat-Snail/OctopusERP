<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { Search, Bell } from '@lucide/vue'
import UserMenu from '@/components/app/UserMenu.vue'
import { useUserStore } from '@/store/modules/user'
import { oidcService } from '@/services/oidcService'

const props = defineProps<{
  unreadCount?: number
}>()

const route = useRoute()
const userStore = useUserStore()

const breadcrumbs = computed(() => {
  const title = route.meta['title'] as string | undefined
  if (!title) return ['OA 协同']
  return ['OA 协同', title]
})



function handleLogout() {
  oidcService.logout()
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

    <!-- Search -->
    <div class="flex items-center gap-1.5 h-7 px-2.5 bg-muted rounded-[var(--radius)] w-[240px] text-[12px] text-muted-foreground cursor-text">
      <Search :size="13" class="shrink-0" />
      <span class="flex-1">搜索...</span>
      <kbd class="font-mono text-[10px] px-1 py-0 rounded border border-border-strong bg-subtle text-muted-foreground">⌘K</kbd>
    </div>

    <!-- Notification bell -->
    <button
      class="relative w-8 h-8 flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted rounded-[var(--radius)] transition-colors cursor-pointer border-0"
      title="通知"
    >
      <Bell :size="16" />
      <span
        v-if="unreadCount && unreadCount > 0"
        class="absolute top-1 right-1 bg-danger text-white text-[9px] font-semibold px-1 py-0 rounded-full min-w-[14px] text-center leading-[1.4]"
      >
        {{ unreadCount > 99 ? '99+' : unreadCount }}
      </span>
    </button>

    <!-- 用户菜单：头像可点，展开显示昵称/邮箱 + 个人资料 + 退出 -->
    <UserMenu :name="userStore.userName" :email="userStore.email" profile-name="Profile" @logout="handleLogout" />
  </header>
</template>
