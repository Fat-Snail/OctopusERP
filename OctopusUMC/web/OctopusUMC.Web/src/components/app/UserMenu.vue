<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import AvatarVue from '@/components/ui/avatar.vue'
import { Building2 } from '@lucide/vue'
import { usePreferences } from '@/composables/usePreferences'
import { useUserStore } from '@/store/modules/user'

const { density, toggleDensity } = usePreferences()
const densityLabel = computed(() =>
  density.value === 'compact' ? '紧凑' : density.value === 'comfy' ? '宽松' : '标准'
)

/**
 * 右上角用户菜单：头像可点击，展开显示「昵称/邮箱 + 当前租户/部门/数据范围 + 权限 + 退出登录」。
 * 各系统 AppShell 共用（复制同一份），新增的租户相关 props 均为可选，兼容老调用。
 */
const props = defineProps<{
  name?: string
  email?: string
  avatar?: string | null
  /** 可选的「个人资料」路由名（如 'Profile' / 'PlmProfile'）；不传则不显示该项 */
  profileName?: string
  /** UMC 身份上下文中的公司/租户与部门，不传则不显示对应行 */
  tenant?: string
  dept?: string
  scopeLabel?: string
}>()

const emit = defineEmits<{ (e: 'logout'): void }>()

const router = useRouter()
const open = ref(false)
const permsOpen = ref(false)
const perms = ref<string[]>([])
const permsLoading = ref(false)
const permsError = ref('')
const root = ref<HTMLElement | null>(null)

const initials = computed(() => (props.name || props.email || '?').slice(0, 2).toUpperCase())

/**
 * 非 UMC 子系统（OA/PLM/…）不单独传 avatar：它们的身份来自 UMC OpenIddict，
 * 头像以 `picture` claim 下发并缓存在 id_token profile 里。这里从 oidc 缓存兜底读取，
 * 这样 9 个前端共用同一份组件即可显示头像，无需各自改 oidcService/store。
 */
function readOidcAvatar(): string {
  try {
    for (let i = 0; i < localStorage.length; i++) {
      const k = localStorage.key(i)
      if (!k || !k.startsWith('oidc.user:')) continue
      const data = JSON.parse(localStorage.getItem(k) || '{}') as {
        profile?: { picture?: string; avatar?: string }
      }
      const a = data?.profile?.picture ?? data?.profile?.avatar
      if (typeof a === 'string' && a) return a
    }
  } catch {
    /* ignore */
  }
  return ''
}

const resolvedAvatar = computed(() => props.avatar || readOidcAvatar())

function toggle() {
  open.value = !open.value
  if (!open.value) {
    permsOpen.value = false
    permsError.value = ''
  }
}

async function togglePerms() {
  permsOpen.value = !permsOpen.value
  if (!permsOpen.value || perms.value.length) return
  permsLoading.value = true
  permsError.value = ''
  try {
    perms.value = useUserStore().permissions
  } catch {
    permsError.value = '权限信息加载失败'
  } finally {
    permsLoading.value = false
  }
}

function onDocClick(e: MouseEvent) {
  if (root.value && !root.value.contains(e.target as Node)) open.value = false
}

function goProfile() {
  open.value = false
  if (props.profileName) router.push({ name: props.profileName }).catch(() => {})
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
      class="flex items-center gap-2 h-8 rounded-[var(--radius)] px-1.5 border-0 bg-transparent cursor-pointer hover:bg-muted"
      @click="toggle"
    >
      <AvatarVue :src="resolvedAvatar || undefined" :fallback="initials" size="sm" />
      <span v-if="name" class="hidden max-w-[120px] truncate text-[12px] text-foreground md:inline">{{ name }}</span>
    </button>

    <div
      v-if="open"
      class="absolute right-0 top-full z-50 mt-1 w-64 overflow-hidden rounded-[var(--radius)] border border-border bg-card shadow-lg"
    >
      <div class="flex items-center gap-3 border-b border-border px-3 py-3">
        <AvatarVue :src="resolvedAvatar || undefined" :fallback="initials" size="lg" />
        <div class="min-w-0">
          <div class="truncate text-[13px] font-medium text-foreground">{{ name || '未命名用户' }}</div>
          <div v-if="email" class="truncate text-[11px] text-muted-foreground">{{ email }}</div>
        </div>
      </div>

      <!-- 租户上下文：来自 UMC 身份，只读，不提供前端切换 -->
      <div class="border-b border-border bg-subtle px-3 py-2.5 space-y-1 text-[11px]">
        <div class="flex items-center gap-1.5 text-foreground">
          <Building2 :size="12" class="shrink-0 text-primary" />
          <span class="text-muted-foreground">当前租户</span>
          <span class="truncate font-medium">{{ tenant || '未知租户' }}</span>
        </div>
        <div v-if="dept" class="flex items-center gap-1.5 text-muted-foreground pl-[18px]">
          <span>所属部门</span><span class="truncate text-foreground">{{ dept }}</span>
        </div>
        <div v-if="scopeLabel" class="flex items-center gap-1.5 text-muted-foreground pl-[18px]">
          <span>数据范围</span><span class="truncate text-foreground">{{ scopeLabel }}</span>
        </div>
        <div class="text-[10px] text-muted-foreground pl-[18px]">由 UMC 身份上下文决定，不支持前端切换</div>
      </div>

      <button
        type="button"
        class="w-full cursor-pointer border-0 bg-transparent px-3 py-2 text-left text-[12px] text-foreground hover:bg-muted flex items-center justify-between"
        @click="togglePerms"
      >
        <span>当前租户权限</span>
        <span class="text-[10px] text-muted-foreground">{{ permsOpen ? '收起' : '查看' }}</span>
      </button>
      <div v-if="permsOpen" class="max-h-40 overflow-y-auto scrollbar-thin border-b border-border bg-subtle px-3 py-2">
        <div v-if="permsLoading" class="text-[11px] text-muted-foreground">加载中...</div>
        <div v-else-if="permsError" class="text-[11px] text-danger">{{ permsError }}</div>
        <div v-else-if="perms.includes('*')" class="text-[11px] text-foreground font-mono">*（全局管理员权限）</div>
        <div v-else-if="perms.length" class="flex flex-wrap gap-1">
          <span v-for="p in perms" :key="p" class="font-mono text-[10px] border border-border bg-card rounded px-1.5 py-0.5">{{ p }}</span>
        </div>
        <div v-else class="text-[11px] text-muted-foreground">暂无权限码</div>
      </div>

      <button
        type="button"
        class="w-full cursor-pointer border-0 bg-transparent px-3 py-2 text-left text-[12px] text-foreground hover:bg-muted flex items-center justify-between"
        @click="toggleDensity"
      >
        <span>表格密度偏好</span>
        <span class="text-muted-foreground">{{ densityLabel }}</span>
      </button>
      <button
        v-if="profileName"
        type="button"
        class="w-full cursor-pointer border-0 bg-transparent px-3 py-2 text-left text-[12px] text-foreground hover:bg-muted"
        @click="goProfile"
      >
        个人资料
      </button>
      <button
        type="button"
        class="w-full cursor-pointer border-0 bg-transparent px-3 py-2 text-left text-[12px] text-danger hover:bg-muted"
        @click="doLogout"
      >
        退出登录
      </button>
    </div>
  </div>
</template>
