<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Icon from '@/components/Icon.vue'
import { usePreferences } from '@/composables/usePreferences'
import { useWorkspaceStore } from '@/stores/workspace'
import { roleLabel } from '@/lib/tenant'

const emit = defineEmits<{ (e: 'logout'): void }>()

const router = useRouter()
const workspace = useWorkspaceStore()
const { density, toggleDensity } = usePreferences()
const densityLabel = computed(() =>
  density.value === 'compact' ? '紧凑' : density.value === 'comfy' ? '宽松' : '标准'
)

const open = ref(false)
const root = ref<HTMLElement | null>(null)
const displayName = computed(() => workspace.identity?.displayName || workspace.identity?.userName || '未命名用户')
const initials = computed(() => displayName.value.slice(0, 2).toUpperCase())

function toggle() { open.value = !open.value }
function onDocClick(e: MouseEvent) {
  if (root.value && !root.value.contains(e.target as Node)) open.value = false
}
function doLogout() {
  open.value = false
  emit('logout')
}
onMounted(() => document.addEventListener('click', onDocClick))
onBeforeUnmount(() => document.removeEventListener('click', onDocClick))
</script>

<template>
  <div ref="root" class="relative">
    <button
      type="button"
      title="账户"
      class="flex h-8 cursor-pointer items-center gap-2 rounded-[var(--radius)] border-0 bg-transparent px-1.5 hover:opacity-80"
      @click="toggle"
    >
      <span class="flex h-7 w-7 items-center justify-center rounded-full text-[11px] font-medium"
        style="background: var(--primary-soft); color: var(--primary-soft-fg)">{{ initials }}</span>
      <span class="hidden max-w-[120px] truncate text-[12px] md:inline" style="color: var(--foreground)">{{ displayName }}</span>
    </button>

    <div
      v-if="open"
      class="absolute right-0 top-full z-50 mt-1 w-64 overflow-hidden rounded-[var(--radius)] border shadow-lg"
      style="background: var(--card); border-color: var(--border)"
    >
      <div class="flex items-center gap-3 border-b px-3 py-3" style="border-color: var(--border)">
        <span class="flex h-9 w-9 items-center justify-center rounded-full text-[13px] font-medium"
          style="background: var(--primary-soft); color: var(--primary-soft-fg)">{{ initials }}</span>
        <div class="min-w-0">
          <div class="truncate text-[13px] font-medium" style="color: var(--foreground)">{{ displayName }}</div>
          <div v-if="workspace.identity?.sub" class="truncate font-mono text-[10.5px]" style="color: var(--muted)">
            {{ workspace.identity.sub }}
          </div>
        </div>
      </div>

      <!-- 租户上下文：来自 Keycloak groups + 服务端校验，WorkspaceSwitcher 是唯一合法切换入口 -->
      <div class="space-y-1 border-b px-3 py-2.5 text-[11px]" style="background: var(--subtle); border-color: var(--border)">
        <div class="flex items-center gap-1.5" style="color: var(--foreground)">
          <Icon name="building" :size="12" />
          <span style="color: var(--muted)">当前租户</span>
          <span class="truncate font-medium">{{ workspace.activeWorkspace?.tenantName || '未选择组织' }}</span>
        </div>
        <div v-if="workspace.activeWorkspace" class="flex items-center gap-1.5 pl-[18px]" style="color: var(--muted)">
          <span>租户角色</span>
          <span class="font-medium" style="color: var(--foreground)">{{ roleLabel(workspace.activeWorkspace.role) }}</span>
        </div>
        <div class="pl-[18px] text-[10px]" style="color: var(--muted)">身份来自独立 Keycloak 域，由服务端校验租户权限</div>
      </div>

      <button
        type="button"
        class="flex w-full cursor-pointer items-center justify-between border-0 bg-transparent px-3 py-2 text-left text-[12px] hover:opacity-80"
        style="color: var(--foreground)"
        @click="toggleDensity"
      >
        <span>表格密度偏好</span>
        <span style="color: var(--muted)">{{ densityLabel }}</span>
      </button>
      <button
        type="button"
        class="flex w-full cursor-pointer items-center justify-between border-0 bg-transparent px-3 py-2 text-left text-[12px] hover:opacity-80"
        style="color: var(--foreground)"
        @click="router.push('/workspaces'); open = false"
      >
        <span>全部工作空间</span>
        <span style="color: var(--muted)">{{ workspace.workspaces.length }}</span>
      </button>
      <button
        type="button"
        class="flex w-full cursor-pointer items-center gap-1.5 border-0 bg-transparent px-3 py-2 text-left text-[12px] hover:opacity-80"
        style="color: var(--danger)"
        @click="doLogout"
      >
        <Icon name="logout" :size="12" />退出登录
      </button>
    </div>
  </div>
</template>
