<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { RefreshCw, Send, Search } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { MRP_FIELDS } from '@/lib/mesFilterFields'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import {
  getMrpRelease,
  getMrpRun,
  getMrpRuns,
  queryAtp,
  releaseMrp,
  runMrp as createMrpRun,
  type AtpQueryResult,
  type MrpReleaseResult,
  type MrpRunResult,
  type MrpRunSummary,
} from '@/api/mrp'

const perms = useMesPermsStore()
const canRun = computed(() => perms.hasPerm('mes:mrp:manage'))

const runs = ref<MrpRunSummary[]>([])

const { filteredRows: filteredRuns, ...filter } = useLocalCustomFilter({ rows: runs, fields: MRP_FIELDS, pageKey: 'mes-mrp', tabPath: '/mrp' })

const selectedRunId = ref<number | null>(null)
const detail = ref<MrpRunResult | null>(null)
const release = ref<MrpReleaseResult | null>(null)
const loading = ref(false)
const running = ref(false)
const releasing = ref(false)
const error = ref('')
const notice = ref('')

const atpSku = ref('')
const atpQty = ref(1)
const atpDate = ref('')
const atpResult = ref<AtpQueryResult | null>(null)
const atpLoading = ref(false)
const atpError = ref('')

function messageOf(e: unknown): string {
  return e instanceof Error ? e.message : '请求失败，请稍后重试'
}

function fmtTime(v?: string | null): string {
  if (!v) return '—'
  return v.replace('T', ' ').slice(0, 16)
}

function fmtQty(v: number): string {
  return Number.isInteger(v) ? String(v) : v.toFixed(2)
}

function kindLabel(kind: string): string {
  if (kind === 'make') return '生产'
  if (kind === 'buy') return '采购'
  return kind
}

function kindClass(kind: string): string {
  if (kind === 'make') return 'bg-primary-soft text-primary-soft-fg'
  if (kind === 'buy') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}

async function loadDetail(id: number) {
  selectedRunId.value = id
  loading.value = true
  error.value = ''
  try {
    detail.value = await getMrpRun(id)
    release.value = await getMrpRelease(id)
  } catch (e) {
    error.value = messageOf(e)
    detail.value = null
    release.value = null
  } finally {
    loading.value = false
  }
}

async function loadRuns() {
  try {
    runs.value = await getMrpRuns()
    if (selectedRunId.value === null && runs.value.length > 0) {
      await loadDetail(runs.value[0]!.runId)
    }
  } catch (e) {
    error.value = messageOf(e)
  }
}

async function runNow() {
  running.value = true
  error.value = ''
  notice.value = ''
  try {
    const result = await createMrpRun()
    detail.value = result
    release.value = null
    selectedRunId.value = result.runId
    runs.value = await getMrpRuns()
    notice.value = 'MRP 运算完成，结果已保存。请查看建议并决定是否释放为草稿单。'
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    running.value = false
  }
}

async function releaseNow() {
  if (selectedRunId.value === null) return
  releasing.value = true
  error.value = ''
  notice.value = ''
  try {
    release.value = await releaseMrp(selectedRunId.value)
    notice.value = '已按建议生成草稿生产订单/采购申请；重复点击不会重复生成。'
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    releasing.value = false
  }
}

async function loadAtp() {
  atpError.value = ''
  atpResult.value = null
  const sku = atpSku.value.trim()
  if (!sku) {
    atpError.value = '请输入 SKU'
    return
  }
  if (!Number.isFinite(atpQty.value) || atpQty.value <= 0) {
    atpError.value = '数量必须大于 0'
    return
  }
  atpLoading.value = true
  try {
    atpResult.value = await queryAtp(sku, atpQty.value, atpDate.value || undefined)
  } catch (e) {
    atpError.value = messageOf(e)
  } finally {
    atpLoading.value = false
  }
}

onMounted(async () => {
  await perms.fetchPerms()
  await loadRuns()
})
</script>

<template>
  <div>
    <PageHeader title="MRP 物料需求计划" sub="订单驱动 · 可用库存 / 在制供应 / BOM 展开">
      <template #actions>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] flex items-center gap-1.5 disabled:opacity-50 disabled:cursor-not-allowed cursor-pointer"
          :disabled="running || !canRun"
          :title="canRun ? '' : '需要 mes:mrp:manage 权限'"
          @click="runNow"
        >
          <RefreshCw :size="13" :class="running ? 'animate-spin' : ''" />
          {{ running ? '运算中…' : '运行 MRP' }}
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-4">
      <CustomFilterBar :filter="filter" :fields="MRP_FIELDS" :count-matches="filter.countMatches" />
      <div v-if="error" class="rounded-[var(--radius-lg)] border border-[color-mix(in_oklch,var(--danger)_30%,transparent)] bg-[color-mix(in_oklch,var(--danger)_8%,transparent)] px-4 py-2.5 text-[12px] text-[var(--danger)]">
        {{ error }}
      </div>
      <div v-if="notice" class="rounded-[var(--radius-lg)] border border-[color-mix(in_oklch,var(--success)_30%,transparent)] bg-[color-mix(in_oklch,var(--success)_8%,transparent)] px-4 py-2.5 text-[12px] text-[var(--success)]">
        {{ notice }}
      </div>

      <section class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
        <div class="flex flex-wrap items-end gap-3">
          <div>
            <label class="block text-[11px] text-muted-foreground mb-1">SKU</label>
            <input v-model="atpSku" placeholder="如 MC-xxx" class="h-[var(--row-h)] w-[180px] px-3 rounded-[var(--radius)] border border-input bg-background text-[12px]" @keyup.enter="loadAtp" />
          </div>
          <div>
            <label class="block text-[11px] text-muted-foreground mb-1">承诺数量</label>
            <input v-model.number="atpQty" type="number" min="0.01" class="h-[var(--row-h)] w-[110px] px-3 rounded-[var(--radius)] border border-input bg-background text-[12px]" @keyup.enter="loadAtp" />
          </div>
          <div>
            <label class="block text-[11px] text-muted-foreground mb-1">需求日期（可选）</label>
            <input v-model="atpDate" type="date" class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input bg-background text-[12px]" />
          </div>
          <button
            class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] flex items-center gap-1.5 hover:bg-subtle cursor-pointer bg-transparent disabled:opacity-50"
            :disabled="atpLoading"
            @click="loadAtp"
          >
            <Search :size="13" />{{ atpLoading ? '查询中…' : '查询 ATP' }}
          </button>
        </div>
        <div v-if="atpError" class="text-[12px] text-[var(--danger)] mt-2">{{ atpError }}</div>
        <div v-if="atpResult" class="mt-3 text-[12px] rounded-[var(--radius)] bg-[var(--subtle)] border border-border p-3">
          <div class="font-medium text-foreground mb-1">{{ atpResult.productCode }} · {{ atpResult.productName }}</div>
          <div class="flex flex-wrap gap-x-5 gap-y-1 text-muted-foreground">
            <span>当前可承诺：<b class="text-foreground">{{ fmtQty(atpResult.availableNow) }}</b></span>
            <span>交期前可承诺：<b class="text-foreground">{{ fmtQty(atpResult.projectedByDate) }}</b></span>
            <span>当前可用库存：{{ fmtQty(atpResult.onHandQty) }}</span>
            <span>已承诺需求：{{ fmtQty(atpResult.firmDemandQty) }}</span>
            <span>交期前在制：{{ fmtQty(atpResult.openSupplyByDate) }}</span>
            <span v-if="!atpResult.canPromiseByDate">缺口：{{ fmtQty(atpResult.shortfallByDate) }}</span>
          </div>
          <div class="mt-1 font-medium" :class="atpResult.canPromiseNow ? 'text-[var(--success)]' : atpResult.canPromiseByDate ? 'text-[var(--warning)]' : 'text-[var(--danger)]'">
            {{ atpResult.canPromiseNow ? '可立即承诺' : atpResult.canPromiseByDate ? '可按交期承诺' : '供应不足' }}
          </div>
        </div>
      </section>

      <div class="grid grid-cols-1 lg:grid-cols-[280px_1fr] gap-4">
        <section class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden self-start">
          <div class="px-4 py-3 border-b border-border text-[13px] font-semibold text-foreground">运行历史</div>
          <div v-if="filteredRuns.length === 0" class="p-5 text-[12px] text-muted-foreground">尚无 MRP 运算记录</div>
          <div v-else class="max-h-[520px] overflow-y-auto">
            <button
              v-for="run in filteredRuns"
              :key="run.runId"
              class="w-full text-left px-4 py-3 border-0 border-b border-border last:border-0 bg-transparent cursor-pointer hover:bg-[var(--subtle)]"
              :class="selectedRunId === run.runId ? 'bg-primary-soft' : ''"
              @click="loadDetail(run.runId)"
            >
              <div class="text-[12px] font-mono text-foreground">{{ run.runCode }}</div>
              <div class="flex items-center justify-between mt-1 text-[11px] text-muted-foreground">
                <span>{{ fmtTime(run.createdAt) }}</span>
                <span>{{ run.suggestionCount }} 条建议</span>
              </div>
            </button>
          </div>
        </section>

        <section class="space-y-4 min-w-0">
          <div v-if="!detail && !loading" class="bg-card border border-border rounded-[var(--radius-lg)] p-8 text-center text-[13px] text-muted-foreground">
            点击“运行 MRP”生成第一份供需建议。
          </div>
          <div v-if="loading" class="bg-card border border-border rounded-[var(--radius-lg)] p-8 text-center text-[13px] text-muted-foreground">加载中…</div>
          <template v-if="detail">
            <div class="grid grid-cols-3 gap-3">
              <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
                <div class="text-[11px] text-muted-foreground">需求行</div>
                <div class="text-[22px] font-semibold font-mono-tnum mt-1">{{ detail.demandLineCount }}</div>
              </div>
              <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
                <div class="text-[11px] text-muted-foreground">建议数</div>
                <div class="text-[22px] font-semibold font-mono-tnum mt-1">{{ detail.suggestions.length }}</div>
              </div>
              <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
                <div class="text-[11px] text-muted-foreground">预警数</div>
                <div class="text-[22px] font-semibold font-mono-tnum mt-1">{{ detail.warnings.length }}</div>
              </div>
            </div>

            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-3 border-b border-border flex items-center justify-between gap-3">
                <div>
                  <div class="text-[13px] font-semibold text-foreground">{{ detail.runCode }}</div>
                  <div class="text-[11px] text-muted-foreground mt-0.5">运算时间 {{ fmtTime(detail.asOfUtc) }}</div>
                </div>
                <button
                  class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] flex items-center gap-1.5 disabled:opacity-50 disabled:cursor-not-allowed cursor-pointer"
                  :disabled="releasing || !canRun || detail.suggestions.length === 0 || !!release"
                  @click="releaseNow"
                >
                  <Send :size="13" />{{ release ? '已释放' : releasing ? '释放中…' : '释放为草稿单' }}
                </button>
              </div>
              <div v-if="release" class="px-4 py-3 border-b border-border bg-[color-mix(in_oklch,var(--success)_6%,transparent)] text-[12px]">
                已释放：生产订单 {{ release.productionOrderIds.length }} 张；采购申请 {{ release.purchaseRequisitionId ?? '无' }}
              </div>
              <div v-if="detail.suggestions.length === 0" class="p-5 text-[12px] text-muted-foreground">本次没有净需求建议。</div>
              <div v-else class="overflow-x-auto">
                <table class="w-full border-collapse">
                  <thead>
                    <tr class="text-left text-[11px] text-muted-foreground bg-[var(--subtle)]">
                      <th class="px-3 py-2 font-medium">类型</th>
                      <th class="px-3 py-2 font-medium">物料/商品</th>
                      <th class="px-3 py-2 font-medium text-right">需求</th>
                      <th class="px-3 py-2 font-medium text-right">可用库存</th>
                      <th class="px-3 py-2 font-medium text-right">在制供应</th>
                      <th class="px-3 py-2 font-medium text-right">净需求</th>
                      <th class="px-3 py-2 font-medium">原因</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="item in detail.suggestions" :key="`${item.type}-${item.itemCode}`" class="border-t border-border align-top">
                      <td class="px-3 py-2.5 text-[12px]"><span class="inline-flex px-2 py-0.5 rounded-full text-[11px] font-medium" :class="kindClass(item.type)">{{ kindLabel(item.type) }}</span></td>
                      <td class="px-3 py-2.5 text-[12px]">
                        <div class="font-mono">{{ item.itemCode }}</div>
                        <div class="text-[11px] text-muted-foreground">{{ item.itemName }}</div>
                      </td>
                      <td class="px-3 py-2.5 text-[12px] font-mono text-right">{{ fmtQty(item.demandQty) }}</td>
                      <td class="px-3 py-2.5 text-[12px] font-mono text-right">{{ fmtQty(item.onHandQty) }}</td>
                      <td class="px-3 py-2.5 text-[12px] font-mono text-right">{{ fmtQty(item.openSupplyQty) }}</td>
                      <td class="px-3 py-2.5 text-[12px] font-mono text-right font-semibold">{{ fmtQty(item.netQty) }}</td>
                      <td class="px-3 py-2.5 text-[11px] text-muted-foreground max-w-[260px]">{{ item.reason }}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>

            <div v-if="detail.warnings.length > 0" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
              <div class="text-[13px] font-semibold text-foreground mb-2">预警</div>
              <ul class="space-y-1 text-[12px] text-[var(--warning)]">
                <li v-for="(w, i) in detail.warnings" :key="i">· {{ w }}</li>
              </ul>
            </div>
          </template>
        </section>
      </div>
    </div>
  </div>
</template>
