<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import AvatarVue from '@/components/ui/avatar.vue'

/**
 * 右上角用户菜单：头像可点击，展开显示「昵称/邮箱 + 个人资料 + 退出登录」。
 * 各系统 AppShell 共用（复制同一份）。avatar 有值显示图片，否则显示昵称首字母。
 */
const props = defineProps<{
  name?: string
  email?: string
  avatar?: string | null
  /** 可选的「个人资料」路由名（如 'Profile' / 'PlmProfile'）；不传则不显示该项 */
  profileName?: string
}>()

const emit = defineEmits<{ (e: 'logout'): void }>()

const router = useRouter()
const open = ref(false)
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
      class="absolute right-0 top-full z-50 mt-1 w-60 overflow-hidden rounded-[var(--radius)] border border-border bg-card shadow-lg"
    >
      <div class="flex items-center gap-3 border-b border-border px-3 py-3">
        <AvatarVue :src="resolvedAvatar || undefined" :fallback="initials" size="lg" />
        <div class="min-w-0">
          <div class="truncate text-[13px] font-medium text-foreground">{{ name || '未命名用户' }}</div>
          <div v-if="email" class="truncate text-[11px] text-muted-foreground">{{ email }}</div>
        </div>
      </div>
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