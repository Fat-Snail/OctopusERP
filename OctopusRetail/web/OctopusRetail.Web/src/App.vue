<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import AppShell from '@/components/app/AppShell.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { logout } from '@/services/oidcService'

const route = useRoute()
const router = useRouter()
const workspace = useWorkspaceStore()
const { syncFromRoute } = useWorkspaceTabs()

const isPublicPage = computed(() => route.meta.public === true)

watch(() => route.path, p => syncFromRoute(p, route.meta['title'] as string | undefined), { immediate: true })

async function bootstrap() {
  if (isPublicPage.value) return
  // 已登录但尚未加载 workspace（例如刷新页面）时补一次
  if (!workspace.hasWorkspaces) {
    await workspace.load()
    if (!workspace.activeWorkspace && workspace.hasWorkspaces) {
      await router.replace('/workspaces')
    }
  }
}

onMounted(bootstrap)
watch(() => route.fullPath, bootstrap)

async function onLogout() {
  workspace.clear()
  await logout()
}
</script>

<template>
  <AppShell v-if="!isPublicPage" @logout="onLogout">
    <KeepAlive :max="12">
      <component :is="route.matched[route.matched.length - 1]?.components?.default" :key="route.fullPath" />
    </KeepAlive>
  </AppShell>
  <router-view v-else />
</template>
