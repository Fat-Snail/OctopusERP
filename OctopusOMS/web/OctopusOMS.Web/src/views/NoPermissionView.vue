<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'

defineOptions({ name: 'NoPermissionView' })

const route = useRoute()
const router = useRouter()

const perm = computed(() => (route.query.perm as string) || '')
const from = computed(() => (route.query.from as string) || '')

function goHome() {
  router.push('/')
}

function goBack() {
  if (from.value && from.value.startsWith('/')) router.push(from.value)
  else router.back()
}
</script>

<template>
  <div class="flex min-h-[70vh] w-full flex-col items-center justify-center px-6 text-center">
    <div class="mb-5 flex h-14 w-14 items-center justify-center rounded-full bg-muted">
      <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" class="text-muted-foreground">
        <rect x="4" y="10" width="16" height="11" rx="2" />
        <path d="M8 10V7a4 4 0 0 1 8 0v3" />
        <circle cx="12" cy="15" r="1.4" fill="currentColor" stroke="none" />
      </svg>
    </div>
    <h1 class="text-[20px] font-medium text-foreground">无权限访问</h1>
    <p class="mt-2 max-w-[440px] text-[13px] leading-relaxed text-muted-foreground">
      当前账号没有打开该页面的权限。若需要访问，请联系系统管理员开通对应权限。
    </p>
    <div
      v-if="perm"
      class="mt-4 rounded-[var(--radius)] border border-border bg-muted px-3 py-2 font-mono text-[12px] text-muted-foreground"
    >
      需要权限：{{ perm }}
    </div>
    <div class="mt-6 flex items-center gap-3">
      <button
        type="button"
        class="h-9 cursor-pointer rounded-[var(--radius)] border border-border bg-card px-4 text-[13px] text-foreground"
        @click="goBack"
      >
        返回上一页
      </button>
      <button
        type="button"
        class="h-9 cursor-pointer rounded-[var(--radius)] border-0 bg-primary px-4 text-[13px] text-primary-foreground"
        @click="goHome"
      >
        前往首页
      </button>
    </div>
  </div>
</template>
