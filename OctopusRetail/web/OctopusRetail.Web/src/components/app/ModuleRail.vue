<script setup lang="ts">
import Icon from '@/components/Icon.vue'

/**
 * Retail 独立身份域的 56px 品牌导轨。
 * 刻意不放入跨系统 ModuleRail 跳转：Retail 用户属于独立 Keycloak 身份域，
 * 跨系统链接会触发 UMC SSO 登录冲突；保留 OC 标识、Retail 图标、设置入口与版本号徽标。
 */
const appVersion = __APP_VERSION__
const buildDate = __BUILD_DATE__
</script>

<template>
  <aside class="flex w-14 shrink-0 flex-col items-center gap-1 border-r py-3"
    style="background: var(--subtle); border-color: var(--border)">
    <div class="mb-2 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg"
      style="background: var(--primary); color: #fff">
      <span class="font-mono text-[12px] font-bold">OC</span>
    </div>

    <button
      type="button"
      title="OctopusRetail · 独立身份域"
      class="flex h-10 w-10 cursor-pointer flex-col items-center justify-center gap-0.5 rounded-lg border-0"
      style="background: var(--primary-soft); color: var(--primary-soft-fg)"
    >
      <Icon name="store" :size="18" />
      <span class="text-[9px] leading-none">零售</span>
    </button>

    <div class="flex-1" />

    <button
      type="button"
      title="设置"
      class="flex h-10 w-10 cursor-pointer items-center justify-center rounded-lg border-0 bg-transparent"
      style="color: var(--muted)"
    >
      <Icon name="sliders" :size="18" />
    </button>

    <div
      class="flex cursor-default select-none flex-col items-center gap-px pb-0.5"
      :title="`${appVersion} build ${buildDate}`"
    >
      <span class="font-mono text-[8px] leading-none" style="color: var(--muted)">{{ appVersion }}</span>
      <span class="font-mono text-[8px] leading-none tracking-tighter" style="color: var(--muted)">{{ buildDate }}</span>
    </div>
  </aside>
</template>
