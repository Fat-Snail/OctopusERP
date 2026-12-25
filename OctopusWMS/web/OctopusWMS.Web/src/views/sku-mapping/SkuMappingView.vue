<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { useWmsPermsStore } from '@/store/modules/wmsPerms'
import { Plus, Pencil, Trash2, Search, X } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import {
  getSkuMappings,
  resolveSku,
  upsertSkuMapping,
  deleteSkuMapping,
} from '@/api/sku-mapping'
import type { SkuMappingRow, SkuMappingInput } from '@/api/sku-mapping/types'

// SKU 映射是主数据配置（wms:master:manage）；「解析」是只读动作，保留给全员。
const perms = useWmsPermsStore()

const rows = ref<SkuMappingRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-sku-mapping-skumappingview', tabPath: '/sku-mappings' })
const total = ref(0)
const keyword = ref('')
const platformFilter = ref('')
const loading = ref(false)
const errorMsg = ref('')

const dialogOpen = ref(false)
const saving = ref(false)

function emptyForm(): SkuMappingInput {
  return {
    platform: 'AMAZON', shopId: '', platformSku: '', msku: null, fnsku: null, asin: null,
    sku: '', barcodeType: 'EAN13', barcode: null, bundleQty: 1,
  }
}
const form = ref<SkuMappingInput>(emptyForm())

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await getSkuMappings({
      platform: platformFilter.value || undefined,
      keyword: keyword.value || undefined,
    })
    rows.value = result.rows
    total.value = result.total
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally {
    loading.value = false
  }
}

onMounted(loadData)

function reset() {
  keyword.value = ''
  platformFilter.value = ''
  loadData()
}

function openCreate() {
  form.value = emptyForm()
  dialogOpen.value = true
}

function openEdit(row: SkuMappingRow) {
  const { mappingId: _id, updatedAt: _at, ...rest } = row
  form.value = { ...rest }
  dialogOpen.value = true
}

async function handleSubmit() {
  if (!form.value.platformSku.trim() || !form.value.sku.trim()) return
  saving.value = true
  errorMsg.value = ''
  try {
    await upsertSkuMapping(form.value)
    dialogOpen.value = false
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    saving.value = false
  }
}

async function handleDelete(row: SkuMappingRow) {
  if (!window.confirm(`确认删除映射 ${row.platform} / ${row.platformSku}？`)) return
  try {
    await deleteSkuMapping(row.mappingId)
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '删除失败'
  }
}

// 拉单解析自测：按平台 SKU 查本库 SKU
const resolvePlatform = ref('AMAZON')
const resolveCode = ref('')
const resolveResult = ref<SkuMappingRow | null>(null)
const resolveNote = ref('')

async function runResolve() {
  resolveResult.value = null
  resolveNote.value = ''
  if (!resolveCode.value.trim()) return
  try {
    resolveResult.value = await resolveSku(resolvePlatform.value, resolveCode.value.trim())
  } catch (e) {
    resolveNote.value = e instanceof Error ? e.message : '未找到映射'
  }
}
</script>

<template>
  <div>
    <PageHeader title="平台 SKU 映射" :sub="`共 ${total} 条映射 / 支持一品多码与套装展开`">
      <template #actions>
        <button
          v-if="perms.hasPerm('wms:master:manage')"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreate"
        >
          <Plus :size="13" />
          新建映射
        </button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="flex items-center justify-between rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">
        <span>{{ errorMsg }}</span>
        <button class="cursor-pointer border-0 bg-transparent text-destructive" @click="errorMsg = ''"><X :size="13" /></button>
      </div>

      <!-- 搜索 + 拉单解析自测 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <select v-model="platformFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部平台</option>
          <option value="AMAZON">Amazon</option>
          <option value="SHOPIFY">Shopify</option>
          <option value="PDD">拼多多</option>
          <option value="DOUYIN">抖音</option>
          <option value="JD">京东</option>
          <option value="TAOBAO">淘宝</option>
        </select>
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input
            v-model="keyword"
            type="text"
            placeholder="搜索平台 SKU / 本库 SKU / ASIN..."
            class="h-[var(--row-h)] w-64 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none"
            @keyup.enter="loadData"
          />
        </div>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="reset">重置</button>

        <div class="w-px h-5 bg-border mx-1" />

        <span class="text-[11px] text-muted-foreground">拉单解析自测</span>
        <select v-model="resolvePlatform" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px] text-foreground focus-visible:outline-none">
          <option value="AMAZON">Amazon</option>
          <option value="SHOPIFY">Shopify</option>
          <option value="PDD">拼多多</option>
          <option value="DOUYIN">抖音</option>
          <option value="JD">京东</option>
          <option value="TAOBAO">淘宝</option>
        </select>
        <input
          v-model="resolveCode"
          type="text"
          placeholder="输入平台 SKU"
          class="h-[var(--row-h)] w-44 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none"
          @keyup.enter="runResolve"
        />
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="runResolve">解析</button>
        <span v-if="resolveResult" class="text-[12px] text-[var(--success)] font-medium">→ {{ resolveResult.sku }}（套装 ×{{ resolveResult.bundleQty }}）</span>
        <span v-else-if="resolveNote" class="text-[12px] text-destructive">{{ resolveNote }}</span>
      </div>

      <!-- 映射列表 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">平台 / 店铺</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">平台 SKU</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">ASIN / MSKU / FNSKU</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">本库 SKU</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">条码</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">套装数</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.mappingId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors">
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.platform }} <span class="text-muted-foreground">{{ row.shopId ? `/ ${row.shopId}` : '' }}</span></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.platformSku }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ [row.asin, row.msku, row.fnsku].filter(Boolean).join(' / ') || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.sku }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ row.barcode ? `${row.barcodeType} · ${row.barcode}` : '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.bundleQty }}</td>
              <td class="px-3 py-2.5 text-[12px]">
                <button v-if="perms.hasPerm('wms:master:manage')" class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground mr-2" title="编辑" @click="openEdit(row)"><Pencil :size="13" /></button>
                <button v-if="perms.hasPerm('wms:master:manage')" class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-destructive" title="删除" @click="handleDelete(row)"><Trash2 :size="13" /></button>
              </td>
            </tr>
            <tr v-if="rows.length === 0">
              <td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 编辑弹窗 -->
    <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="dialogOpen = false">
      <div class="w-full max-w-xl max-h-[90vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">平台 SKU 映射</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground" @click="dialogOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-5 grid grid-cols-2 gap-3">
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">平台 <span class="text-destructive">*</span></label>
            <select v-model="form.platform" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
              <option value="AMAZON">Amazon</option>
              <option value="SHOPIFY">Shopify</option>
              <option value="PDD">拼多多</option>
              <option value="DOUYIN">抖音</option>
              <option value="JD">京东</option>
              <option value="TAOBAO">淘宝</option>
            </select>
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">店铺 ID（空=全店通用）</label>
            <input v-model="form.shopId" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">平台 SKU <span class="text-destructive">*</span></label>
            <input v-model="form.platformSku" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">本库 SKU <span class="text-destructive">*</span></label>
            <input v-model="form.sku" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">ASIN</label>
            <input v-model="form.asin" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">MSKU</label>
            <input v-model="form.msku" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">FNSKU</label>
            <input v-model="form.fnsku" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">套装数量（1 平台件 = N 本库件）</label>
            <input v-model.number="form.bundleQty" type="number" min="1" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">条码类型</label>
            <select v-model="form.barcodeType" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
              <option value="EAN13">EAN13</option>
              <option value="UPC">UPC</option>
              <option value="FNSKU">FNSKU</option>
              <option value="ASIN">ASIN</option>
            </select>
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">条码值</label>
            <input v-model="form.barcode" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
        </div>
        <div class="flex justify-end gap-2 px-5 py-3.5 border-t border-border">
          <button class="h-8 px-4 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="dialogOpen = false">取消</button>
          <button
            class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] font-medium cursor-pointer border-0 disabled:opacity-50"
            :disabled="saving || !form.platformSku.trim() || !form.sku.trim()"
            @click="handleSubmit"
          >{{ saving ? '保存中...' : '保存' }}</button>
        </div>
      </div>
    </div>
  </div>
</template>
