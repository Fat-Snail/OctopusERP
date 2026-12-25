<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { preview, push, type InventoryPushRow, type InventoryPushResult } from '@/api/inventory-share'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'

const drawerOpen = ref(false)
const drawerProductId = ref<number | null>(null)
function openProduct(id: number) {
  drawerProductId.value = id
  drawerOpen.value = true
}

const rows = ref<InventoryPushRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows, pageKey: 'wms-inventory-share', tabPath: '/inventory-share' })
const loading = ref(false)
const pushing = ref(false)
const errorMsg = ref('')
const result = ref<InventoryPushResult | null>(null)

async function load() {
  loading.value = true
  errorMsg.value = ''
  try {
    const r = await preview()
    rows.value = r.rows
  } catch (e: any) {
    errorMsg.value = e?.message || '加载失败'
  } finally {
    loading.value = false
  }
}

async function doPush() {
  pushing.value = true
  errorMsg.value = ''
  try {
    result.value = await push()
    await load()
  } catch (e: any) {
    errorMsg.value = e?.message || '推送失败'
  } finally {
    pushing.value = false
  }
}

const totalSellable = () => rows.value.reduce((s, r) => s + r.sellableQty, 0)
const totalTransit = () => rows.value.reduce((s, r) => s + r.inTransitQty, 0)

onMounted(load)
</script>

<template>
  <div class="page">
    <div class="toolbar">
      <div>
        <h2>多渠道库存共享</h2>
        <p class="hint">WMS 按 PLM 商品 + 仓库汇总可售库存（仅完税，扣除锁定），在途单独列示不可承诺；推送 OMS 后按 SKU 映射覆盖到全部渠道，防止超卖。</p>
      </div>
      <div class="actions">
        <button @click="load" :disabled="loading">刷新</button>
        <button class="primary" @click="doPush" :disabled="pushing || loading">
          {{ pushing ? '推送中…' : '推送到 OMS' }}
        </button>
      </div>
    </div>

    <div v-if="errorMsg" class="error">{{ errorMsg }}</div>
    <div v-if="result" class="notice" :class="result.status">
      {{ result.message }}（状态：{{ result.status }}，成功 {{ result.pushed }} / 失败 {{ result.failed }}）
    </div>

    <div class="summary">
      <div class="card"><span>可推送 SKU×仓</span><strong>{{ filteredRows.length }}</strong></div>
      <div class="card"><span>可售总量</span><strong>{{ totalSellable() }}</strong></div>
      <div class="card"><span>在途（不可售）</span><strong>{{ totalTransit() }}</strong></div>
    </div>

          <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
<div class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>PLM 商品</th><th>SKU</th><th>仓库</th><th>目的国</th>
            <th>库存属性</th><th>可售</th><th>锁定</th><th>在途</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="r in filteredRows" :key="`${r.plmProductId}-${r.warehouseCode}-${r.stockType}`">
            <td>
              <button class="product-link" title="查看 PLM 商品详情" @click="openProduct(r.plmProductId)">
                {{ r.productName }}
              </button>
              <span class="muted">#{{ r.plmProductId }}</span>
            </td>
            <td>{{ r.skuCode || '—' }}</td>
            <td>{{ r.warehouseName }} <span class="muted">{{ r.warehouseCode }}</span></td>
            <td>{{ r.countryCode }}</td>
            <td><span class="tag">{{ r.stockType }}</span></td>
            <td class="num sellable">{{ r.sellableQty }}</td>
            <td class="num">{{ r.lockedQty }}</td>
            <td class="num transit">{{ r.inTransitQty }}</td>
          </tr>
          <tr v-if="filteredRows.length === 0">
            <td colspan="8" class="empty">暂无可推送库存（需 PLM 商品 + 完税库存）</td>
          </tr>
        </tbody>
      </table>
    </div>

    <ProductDetailDrawer :open="drawerOpen" :product-id="drawerProductId" @close="drawerOpen = false" />
  </div>
</template>

<style scoped>
.page { padding: 16px; }
.product-link { border: 0; background: transparent; padding: 0; color: #1677ff; cursor: pointer; font: inherit; }
.product-link:hover { text-decoration: underline; }
.toolbar { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; }
.hint { color: #888; font-size: 12px; max-width: 700px; margin: 4px 0 0; }
.actions { display: flex; gap: 8px; flex-shrink: 0; }
button { padding: 6px 14px; border: 1px solid #d0d7de; border-radius: 4px; background: #fff; cursor: pointer; }
button.primary { background: #1677ff; color: #fff; border-color: #1677ff; }
button:disabled { opacity: .6; cursor: not-allowed; }
.error { margin-top: 12px; padding: 8px 12px; background: #fff2f0; color: #cf1322; border-radius: 4px; }
.notice { margin-top: 12px; padding: 8px 12px; border-radius: 4px; background: #f6ffed; color: #389e0d; }
.notice.partial { background: #fffbe6; color: #d48806; }
.summary { display: flex; gap: 12px; margin: 16px 0; }
.card { flex: 1; padding: 12px 16px; border: 1px solid #f0f0f0; border-radius: 6px; background: #fafafa; display: flex; flex-direction: column; gap: 4px; }
.card span { font-size: 12px; color: #888; }
.card strong { font-size: 20px; }
.table-wrap { overflow-x: auto; }
table { width: 100%; border-collapse: collapse; font-size: 13px; }
th, td { padding: 8px 10px; border-bottom: 1px solid #f0f0f0; text-align: left; white-space: nowrap; }
th { background: #fafafa; color: #555; }
.num { text-align: right; font-variant-numeric: tabular-nums; }
.sellable { color: #389e0d; font-weight: 600; }
.transit { color: #d48806; }
.muted { color: #aaa; font-size: 11px; }
.tag { padding: 2px 6px; border: 1px solid #d9d9d9; border-radius: 3px; font-size: 11px; color: #666; }
.empty { text-align: center; color: #aaa; padding: 24px; }
</style>
