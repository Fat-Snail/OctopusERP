<script setup lang="ts">
import { Briefcase, ArrowRight } from '@lucide/vue'
import { useRoute } from 'vue-router'
import { oidcService } from '@/services/oidcService'

const route = useRoute()

function handleSSOLogin() {
  const redirect = typeof route.query.redirect === 'string' ? route.query.redirect : undefined
  void oidcService.login(redirect)
}
</script>

<template>
  <div class="min-h-screen flex items-center justify-center bg-gradient-to-br from-[oklch(0.96_0.03_250)] to-[oklch(0.97_0.02_220)] px-4">
    <div class="w-full max-w-[400px] bg-card border border-border rounded-[var(--radius-lg)] shadow-sm p-8">
      <!-- Logo + title -->
      <div class="text-center mb-8">
        <div class="w-14 h-14 bg-primary rounded-xl flex items-center justify-center mx-auto mb-4">
          <Briefcase :size="28" class="text-primary-foreground" />
        </div>
        <h1 class="text-[24px] font-bold text-foreground tracking-[-0.01em]">OctopusOA</h1>
        <p class="text-[13px] text-muted-foreground mt-1">企业办公协同系统</p>
      </div>

      <!-- Divider -->
      <div class="h-px bg-border mb-6" />

      <!-- SSO button -->
      <button
        class="w-full flex items-center justify-center gap-2 h-10 bg-primary text-primary-foreground rounded-[var(--radius)] text-[13px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
        @click="handleSSOLogin"
      >
        <ArrowRight :size="16" />
        使用 OctopusUMC 账号登录（SSO）
      </button>

      <p class="text-center text-[11px] text-muted-foreground mt-4 leading-relaxed">
        通过 OctopusUMC 统一用户中心进行身份认证<br>无需单独注册账号
      </p>
    </div>
  </div>
</template>
