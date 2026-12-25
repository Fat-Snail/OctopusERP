<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { useWmsPermsStore } from '@/store/modules/wmsPerms'
import { Plus, Pencil, Trash2, Search, X } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import {
  getCustomsProducts,
  upsertCustomsProduct,
  deleteCustomsProduct,
  validateCustomsProducts,
} from '@/api/customs'
import type { CustomsProductRow, CustomsProductInput, CustomsValidation } from '@/api/customs/types'

// 商品名 → PLM 详情（SKU 库存 / 成本 / 条码），档案页本身只存申报要素
// 报关档案属于关务配置（wms:customs:manage），当前仅 admin 具备。
const perms = useWmsPermsStore()

const productOpen = ref(false)
const productId = ref<number | null>(null)
function openProduct(id: number | null) {
  if (!id) return
  productId.value = id
  productOpen.value = true
}

const rows = ref<CustomsProductRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-customs-customsproductview', tabPath: '/customs-products' })
const total = ref(0)
const keyword = ref('')
const loading = ref(false)
const errorMsg = ref('')

const dialogOpen = ref(false)
const editingId = ref<number | null>(null)
const saving = ref(false)

function emptyForm(): CustomsProductInput {
  return {
    plmProductId: 0,
    productName: '',
    hsCode: '',
    declareNameZh: '',
    declareNameEn: '',
    material: null,
    usage: null,
    originCountry: 'CN',
    declareValue: 0,
    grossWeight: 0,
    netWeight: 0,
    length: 0,
    width: 0,
    height: 0,
    batteryFlag: false,
    hazardousFlag: false,
    certificationJson: null,
  }
}

const form = ref<CustomsProductInput>(emptyForm())

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await getCustomsProducts(keyword.value || undefined)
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
  loadData()
}

function openCreate() {
  editingId.value = null
  form.value = emptyForm()
  dialogOpen.value = true
}

function openEdit(row: CustomsProductRow) {
  editingId.value = row.customsProductId
  const { customsProductId: _id, updatedAt: _at, ...rest } = row
  form.value = { ...rest }
  dialogOpen.value = true
}

async function handleSubmit() {
  if (!form.value.plmProductId || !form.value.productName.trim() || !form.value.hsCode.trim()) return
  saving.value = true
  errorMsg.value = ''
  try {
    await upsertCustomsProduct(form.value)
    dialogOpen.value = false
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    saving.value = false
  }
}

async function handleDelete(row: CustomsProductRow) {
  if (!window.confirm(`确认删除 PLM 商品 ${row.plmProductId} 的跨境档案？`)) return
  try {
    await deleteCustomsProduct(row.customsProductId)
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '删除失败'
  }
}

// 跨境下单前档案完整性校验（仿真阶段手动触发）
const validateIds = ref('')
const validating = ref(false)
const validation = ref<CustomsValidation | null>(null)

async function runValidation() {
  const ids = validateIds.value.split(/[,，\s]+/).map(x => Number(x.trim())).filter(x => x > 0)
  if (ids.length === 0) return
  validating.value = true
  try {
    validation.value = await validateCustomsProducts(ids)
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '校验失败'
  } finally {
    validating.value = false
  }
}
</script>

<template>
  <div>
    <PageHeader title="商品跨境档案" :sub="`共 ${total} 条申报档案`">
      <template #actions>
        <button
          v-if="perms.hasPerm('wms:customs:manage')"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreate"
        >
          <Plus :size="13" />
          新建档案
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

      <!-- 搜索 + 申报要素校验 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input
            v-model="keyword"
            type="text"
            placeholder="搜索商品 / HS Code / 中文申报名..."
            class="h-[var(--row-h)] w-64 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none"
            @keyup.enter="loadData"
          />
        </div>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="reset">重置</button>

        <div class="w-px h-5 bg-border mx-1" />

        <input
          v-model="validateIds"
          type="text"
          placeholder="PLM 商品 ID，逗号分隔"
          class="h-[var(--row-h)] w-56 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none"
        />
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer disabled:opacity-50"
          :disabled="validating"
          @click="runValidation"
        >校验申报要素</button>
        <span v-if="validation" :class="['text-[12px] font-medium', validation.valid ? 'text-[var(--success)]' : 'text-destructive']">
          {{ validation.valid ? '校验通过' : `${validation.errors.length} 项缺失` }}
        </span>
      </div>

      <div v-if="validation && !validation.valid" class="bg-card border border-destructive/40 rounded-[var(--radius-lg)] p-3">
        <ul class="list-disc pl-5 space-y-1 text-[12px] text-destructive">
          <li v-for="(err, idx) in validation.errors" :key="idx">{{ err }}</li>
        </ul>
      </div>

      <!-- 档案列表 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">PLM ID</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">商品名称</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">HS Code</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">申报品名（中/英）</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">原产国</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">申报价值</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">毛重(kg)</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">属性</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.customsProductId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.plmProductId }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground"><button class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0 text-[12px]" @click="openProduct(row.plmProductId)">{{ row.productName }}</button></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.hsCode || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.declareNameZh }} / <span class="text-muted-foreground">{{ row.declareNameEn || '—' }}</span></td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.originCountry }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.declareValue }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.grossWeight }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">
                <span v-if="row.batteryFlag" class="inline-block px-1.5 py-0.5 mr-1 rounded bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]">含电池</span>
                <span v-if="row.hazardousFlag" class="inline-block px-1.5 py-0.5 rounded bg-destructive/15 text-destructive">危险品</span>
                <span v-if="!row.batteryFlag && !row.hazardousFlag">—</span>
              </td>
              <td class="px-3 py-2.5 text-[12px]">
                <button v-if="perms.hasPerm('wms:customs:manage')" class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground mr-2" title="编辑" @click="openEdit(row)"><Pencil :size="13" /></button>
                <button v-if="perms.hasPerm('wms:customs:manage')" class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-destructive" title="删除" @click="handleDelete(row)"><Trash2 :size="13" /></button>
              </td>
            </tr>
            <tr v-if="filteredRows.length === 0">
              <td colspan="9" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 编辑弹窗 -->
    <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="dialogOpen = false">
      <div class="w-full max-w-2xl max-h-[90vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">{{ editingId ? '编辑跨境档案' : '新建跨境档案' }}</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground" @click="dialogOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-5 grid grid-cols-2 gap-3">
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">PLM 商品 ID <span class="text-destructive">*</span></label>
            <input v-model.number="form.plmProductId" type="number" min="1" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">商品名称 <span class="text-destructive">*</span></label>
            <input v-model="form.productName" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">HS Code <span class="text-destructive">*</span></label>
            <input v-model="form.hsCode" type="text" placeholder="如 8517130000" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">原产国</label>
            <input v-model="form.originCountry" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">中文申报名</label>
            <input v-model="form.declareNameZh" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">英文申报名</label>
            <input v-model="form.declareNameEn" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">材质</label>
            <input v-model="form.material" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">用途</label>
            <input v-model="form.usage" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">申报价值</label>
            <input v-model.number="form.declareValue" type="number" min="0" step="0.01" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">毛重 / 净重 (kg)</label>
            <div class="flex gap-2">
              <input v-model.number="form.grossWeight" type="number" min="0" step="0.01" placeholder="毛重" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model.number="form.netWeight" type="number" min="0" step="0.01" placeholder="净重" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">长 / 宽 / 高 (cm)</label>
            <div class="flex gap-1.5">
              <input v-model.number="form.length" type="number" min="0" step="0.01" placeholder="长" class="w-full h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model.number="form.width" type="number" min="0" step="0.01" placeholder="宽" class="w-full h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model.number="form.height" type="number" min="0" step="0.01" placeholder="高" class="w-full h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>
          </div>
          <div class="flex items-end gap-5 pb-1.5">
            <label class="flex items-center gap-1.5 text-[12px] text-foreground cursor-pointer"><input v-model="form.batteryFlag" type="checkbox" class="cursor-pointer" /> 含电池</label>
            <label class="flex items-center gap-1.5 text-[12px] text-foreground cursor-pointer"><input v-model="form.hazardousFlag" type="checkbox" class="cursor-pointer" /> 危险品</label>
          </div>
          <div class="col-span-2">
            <label class="block text-[12px] font-medium text-foreground mb-1.5">认证信息（JSON，选填）</label>
            <input v-model="form.certificationJson" type="text" placeholder='如 {"CE":true}' class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
        </div>
        <div class="flex justify-end gap-2 px-5 py-3.5 border-t border-border">
          <button class="h-8 px-4 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="dialogOpen = false">取消</button>
          <button
            class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] font-medium cursor-pointer border-0 disabled:opacity-50"
            :disabled="saving || !form.plmProductId || !form.productName.trim() || !form.hsCode.trim()"
            @click="handleSubmit"
          >{{ saving ? '保存中...' : '保存' }}</button>
        </div>
      </div>
    </div>

    <ProductDetailDrawer :open="productOpen" :product-id="productId" @close="productOpen = false" />
  </div>
</template>
