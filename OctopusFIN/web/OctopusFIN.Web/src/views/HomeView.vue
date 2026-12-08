<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { useRouter } from 'vue-router'
import { FileText, Landmark, ReceiptText, CalendarRange } from '@lucide/vue'
import { useUserStore } from '@/store/modules/user'
import { useFinPermsStore } from '@/store/modules/finPerms'
import { getCurrentPeriod, getAccounts, getVouchers, getArList, getApList, type Period } from '@/api'

const router = useRouter()
const userStore = useUserStore()
const perms = useFinPermsStore()
const period = ref<Period | null>(null)
const accountCount = ref(0)
const draftCount = ref(0)
const arAmount = ref(0)
const apAmount = ref(0)

const greeting = computed(() => {
  const h = new Date().getHours()
  return h < 12 ? '早上好' : h < 18 ? '下午好' : '晚上好'
})

// 零权限用户（如普通员工）不应该看到一排跳空页面的入口，也不应该
// 发一串注定 403 的请求——这里直接给空态，而不是让概览页“看起来坏了”。
const denied = computed(() => perms.loaded && !perms.hasPerm('fin:voucher:read')
  && !perms.hasPerm('fin:account:read') && !perms.hasPerm('fin:ar:read')
  && !perms.hasPerm('fin:period:read') && !perms.hasPerm('fin:report:read'))

const cards = computed(() =>
  [
    { perm: 'fin:period:read', label: '当前会计期间', value: period.value?.periodCode ?? '—', icon: CalendarRange, path: '/periods', color: 'text-[var(--primary-soft-fg)]', bg: 'bg-primary-soft' },
    { perm: 'fin:account:read', label: '会计科目数', value: String(accountCount.value), icon: Landmark, path: '/accounts', color: 'text-[var(--info)]', bg: 'bg-[color-mix(in_oklch,var(--info)_12%,transparent)]' },
    { perm: 'fin:voucher:read', label: '待过账凭证', value: String(draftCount.value), icon: FileText, path: '/vouchers', color: 'text-[var(--warning)]', bg: 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)]' },
    { perm: 'fin:ar:read', label: '应收未结 (¥)', value: arAmount.value.toLocaleString('zh-CN', { maximumFractionDigits: 0 }), icon: ReceiptText, path: '/ar-ap', color: 'text-[var(--success)]', bg: 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)]' },
  ].filter(c => perms.hasPerm(c.perm)))

const quickLinks = computed(() =>
  [
    { perm: 'fin:voucher:write', label: '录入凭证', path: '/vouchers' },
    { perm: 'fin:account:manage', label: '会计科目', path: '/accounts' },
    { perm: 'fin:ar:read', label: '应收应付', path: '/ar-ap' },
    { perm: 'fin:report:read', label: '财务报表', path: '/reports' },
  ].filter(q => perms.hasPerm(q.perm)))

onMounted(async () => {
  if (!perms.loaded) await perms.fetchPerms()
  if (denied.value) return

  const [p, a, v, ar, ap] = await Promise.allSettled([
    getCurrentPeriod(), getAccounts(), getVouchers({ status: 'draft', pageNum: 1, pageSize: 1 }), getArList(), getApList(),
  ])
  if (p.status === 'fulfilled') period.value = p.value
  if (a.status === 'fulfilled') accountCount.value = a.value.length
  if (v.status === 'fulfilled') draftCount.value = v.value.total
  if (ar.status === 'fulfilled') arAmount.value = ar.value.reduce((s, r) => s + (r.amount - r.receivedAmount), 0)
  if (ap.status === 'fulfilled') apAmount.value = ap.value.reduce((s, r) => s + (r.amount - r.paidAmount), 0)
})
</script>

<template>
  <div>
    <div class="px-5 pt-4 pb-3 bg-card border-b border-border">
      <h1 class="text-[18px] font-semibold text-foreground">{{ greeting }}，{{ userStore.userName || '用户' }}</h1>
      <p class="text-[12px] text-muted-foreground mt-0.5">财务概览 · 应付未结 ¥ {{ apAmount.toLocaleString('zh-CN', { maximumFractionDigits: 0 }) }}</p>
    </div>
    <div v-if="denied" class="p-5">
      <div class="rounded-[var(--radius-lg)] border border-dashed border-border p-10 text-center">
        <p class="text-[14px] font-medium text-foreground">你没有财务数据的访问权限</p>
        <p class="mt-1.5 text-[12px] text-muted-foreground">
          报销、请假等日常流程请在 OA 协同中发起；如需查看财务报表，请联系管理员分配财务角色。
        </p>
      </div>
    </div>
    <div v-else class="p-5 space-y-5">
      <div class="grid grid-cols-4 gap-4">
        <div v-for="c in cards" :key="c.label" class="bg-card border border-border rounded-[var(--radius-lg)] p-4 cursor-pointer hover:border-primary/40 transition-colors" @click="router.push(c.path)">
          <div class="flex items-start justify-between mb-3">
            <span class="text-[12px] text-muted-foreground">{{ c.label }}</span>
            <div :class="[c.bg, 'w-8 h-8 rounded-lg flex items-center justify-center']"><component :is="c.icon" :size="16" :class="c.color" /></div>
          </div>
          <div class="text-[20px] font-semibold font-mono-tnum text-foreground truncate">{{ c.value }}</div>
        </div>
      </div>
      <div>
        <h2 class="text-[14px] font-semibold text-foreground mb-3">快捷入口</h2>
        <div class="flex flex-wrap gap-3">
          <button v-for="q in quickLinks" :key="q.path" class="px-4 py-2 bg-card border border-border rounded-[var(--radius)] text-[12px] hover:border-primary/40 cursor-pointer" @click="router.push(q.path)">{{ q.label }}</button>
        </div>
      </div>
    </div>
  </div>
</template>
