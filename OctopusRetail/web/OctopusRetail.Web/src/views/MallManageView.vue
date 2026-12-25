<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import {
  addSelfProduct,
  getPlmSelection,
  listFromPlm,
  listProducts,
  offlineProduct,
  searchPlm,
  updateStock,
  type MallProduct,
  type PlmProductSummary,
  type PlmSelection,
} from '@/api/mall'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/retailFilterFields'

const products = ref<MallProduct[]>([])
const productFilter = useDynamicLocalCustomFilter({ rows: products, pageKey: 'retail:mall-products', tabPath: '/mall/products' })
const { filteredRows, fields } = productFilter
const loading = ref(false)
const error = ref<string | null>(null)
const notice = ref<string | null>(null)

const selfForm = reactive({ name: '', price: 0, availableQty: 0 })

const plmKeyword = ref('')
const plmSearching = ref(false)
const plmResults = ref<PlmProductSummary[]>([])
const plmFilter = useDynamicLocalCustomFilter({ rows: plmResults, pageKey: 'retail:plm-selection', tabPath: '/mall/products' })
const { filteredRows: filteredPlm, fields: plmFields } = plmFilter
const plmSelected = ref<PlmSelection | null>(null)
const plmSkuId = ref(0)
const plmPrice = ref(0)
const plmLockQty = ref(1)

const editingId = ref<number | null>(null)
const stockDraft = ref(0)

const statusText: Record<string, string> = { listed: '在售', offline: '已下架', draft: '草稿' }
const statusClass: Record<string, string> = {
  listed: 'bg-green-50 text-green-700',
  offline: 'bg-gray-100 text-gray-500',
  draft: 'bg-amber-50 text-amber-700',
}

async function load() {
  loading.value = true
  error.value = null
  try {
    products.value = await listProducts()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    loading.value = false
  }
}

async function submitSelf() {
  error.value = null
  notice.value = null
  try {
    await addSelfProduct({
      name: selfForm.name,
      price: Number(selfForm.price),
      availableQty: Number(selfForm.availableQty),
    })
    selfForm.name = ''
    selfForm.price = 0
    selfForm.availableQty = 0
    notice.value = '已添加商品'
    await load()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  }
}

async function doSearchPlm() {
  error.value = null
  plmSearching.value = true
  try {
    plmResults.value = (await searchPlm(plmKeyword.value.trim())).rows
    plmSelected.value = null
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    plmSearching.value = false
  }
}

async function pickPlm(p: PlmProductSummary) {
  error.value = null
  try {
    const sel = await getPlmSelection(p.productId)
    plmSelected.value = sel
    const first = sel.skus[0]
    plmSkuId.value = first?.skuId ?? 0
    plmPrice.value = first?.price ?? 0
    plmLockQty.value = 1
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  }
}

function onPlmSkuChange() {
  const sku = plmSelected.value?.skus.find((s) => s.skuId === plmSkuId.value)
  if (sku) plmPrice.value = sku.price
}

async function submitPlmSelection() {
  if (!plmSelected.value || !plmSkuId.value) {
    error.value = '请先选择商品与 SKU'
    return
  }
  error.value = null
  notice.value = null
  try {
    await listFromPlm({
      plmProductId: plmSelected.value.productId,
      plmSkuId: plmSkuId.value,
      name: plmSelected.value.productName,
      price: Number(plmPrice.value),
      lockQty: Number(plmLockQty.value),
    })
    notice.value = '已从 PLM 选中并锁定库存上架'
    plmSelected.value = null
    plmResults.value = []
    plmKeyword.value = ''
    await load()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  }
}

function startStock(p: MallProduct) {
  editingId.value = p.id
  stockDraft.value = p.availableQty
}

async function saveStock(p: MallProduct) {
  error.value = null
  try {
    await updateStock(p.id, Number(stockDraft.value))
    editingId.value = null
    await load()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  }
}

async function takeOffline(p: MallProduct) {
  error.value = null
  try {
    await offlineProduct(p.id)
    await load()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  }
}

onMounted(load)
</script>

<template>
  <div class="mx-auto max-w-5xl px-5 py-6">
    <h1 class="mb-1 text-lg font-semibold">商品管理</h1>
    <p class="mb-4 text-xs text-gray-400">
      自主添加（本地库存）或从 PLM 选品并锁定 WMS 库存上架。仅店长/管理员可见。
    </p>

    <p v-if="error" class="mb-3 rounded-md bg-red-50 px-3 py-2 text-sm text-red-600">{{ error }}</p>
    <p v-if="notice" class="mb-3 rounded-md bg-green-50 px-3 py-2 text-sm text-green-700">{{ notice }}</p>

    <div class="mb-6 grid grid-cols-1 gap-4 md:grid-cols-2">
      <!-- 自主添加 -->
      <form class="rounded-lg border border-gray-200 bg-white p-4" @submit.prevent="submitSelf">
        <h2 class="mb-3 text-sm font-medium">自主添加商品</h2>
        <div class="space-y-2">
          <input v-model="selfForm.name" placeholder="商品名" class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm" />
          <div class="flex gap-2">
            <input v-model.number="selfForm.price" type="number" min="0" step="0.01" placeholder="价格" class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm" />
            <input v-model.number="selfForm.availableQty" type="number" min="0" step="1" placeholder="库存" class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm" />
          </div>
        </div>
        <button type="submit" class="mt-3 rounded-md bg-blue-600 px-4 py-1.5 text-sm text-white hover:bg-blue-700">
          添加
        </button>
      </form>

      <!-- 从 PLM 选品 -->
      <div class="rounded-lg border border-gray-200 bg-white p-4">
        <h2 class="mb-3 text-sm font-medium">从 PLM 选品上架</h2>
        <div class="flex gap-2">
          <input
            v-model="plmKeyword"
            placeholder="搜索 PLM 商品名（留空看全部）"
            class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm"
            @keyup.enter="doSearchPlm"
          />
          <button
            type="button"
            :disabled="plmSearching"
            class="shrink-0 rounded-md border border-gray-300 px-3 text-sm hover:bg-gray-50 disabled:opacity-60"
            @click="doSearchPlm"
          >
            {{ plmSearching ? '搜索中…' : '搜索' }}
          </button>
        </div>

        <CustomFilterBar v-if="plmResults.length && !plmSelected" :filter="plmFilter" :fields="plmFields" :count-matches="plmFilter.countMatches" />
        <ul v-if="plmResults.length && !plmSelected" class="mt-2 max-h-48 overflow-auto rounded-md border border-gray-100">
          <li
            v-for="p in filteredPlm"
            :key="p.productId"
            class="flex cursor-pointer items-center justify-between border-b border-gray-100 px-3 py-2 text-sm last:border-0 hover:bg-gray-50"
            @click="pickPlm(p)"
          >
            <span class="truncate" :title="p.productName">{{ p.productName }}</span>
            <span class="ml-2 shrink-0 text-xs text-gray-400">
              ¥{{ p.minPrice }}~{{ p.maxPrice }} · {{ p.skuCount }} SKU
            </span>
          </li>
        </ul>

        <div v-if="plmSelected" class="mt-3 space-y-2">
          <div class="flex items-center justify-between">
            <span class="text-sm font-medium">{{ plmSelected.productName }}</span>
            <button type="button" class="text-xs text-gray-400" @click="plmSelected = null">重新选择</button>
          </div>
          <select
            v-model.number="plmSkuId"
            class="w-full rounded-md border border-gray-300 px-2 py-1.5 text-sm"
            @change="onPlmSkuChange"
          >
            <option v-for="s in plmSelected.skus" :key="s.skuId" :value="s.skuId">
              {{ s.skuCode }} · 可用 {{ s.available }} · ¥{{ s.price }}
            </option>
          </select>
          <div class="flex gap-2">
            <input v-model.number="plmPrice" type="number" min="0" step="0.01" placeholder="售价" class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm" />
            <input v-model.number="plmLockQty" type="number" min="1" step="1" placeholder="锁定库存" class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm" />
          </div>
          <button
            type="button"
            class="w-full rounded-md bg-blue-600 px-4 py-2 text-sm text-white hover:bg-blue-700"
            @click="submitPlmSelection"
          >
            锁定并上架
          </button>
        </div>
      </div>
    </div>

    <CustomFilterBar :filter="productFilter" :fields="fields" :count-matches="productFilter.countMatches" />

    <div class="overflow-hidden rounded-lg border border-gray-200 bg-white">
      <table class="w-full text-sm">
        <thead class="bg-gray-50 text-left text-xs text-gray-500">
          <tr>
            <th class="px-4 py-2">名称</th>
            <th class="px-4 py-2">来源</th>
            <th class="px-4 py-2">价格</th>
            <th class="px-4 py-2">可售</th>
            <th class="px-4 py-2">状态</th>
            <th class="px-4 py-2">操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-if="loading"><td colspan="6" class="px-4 py-4 text-center text-gray-400">加载中…</td></tr>
          <tr v-else-if="!filteredRows.length"><td colspan="6" class="px-4 py-4 text-center text-gray-400">暂无商品</td></tr>
          <tr v-for="p in filteredRows" :key="p.id" class="border-t border-gray-100">
            <td class="px-4 py-2">{{ p.name }}</td>
            <td class="px-4 py-2 text-gray-500">{{ p.sourceType === 'plm' ? 'PLM' : '自建' }}</td>
            <td class="px-4 py-2">¥{{ p.price }}</td>
            <td class="px-4 py-2">
              <template v-if="editingId === p.id">
                <input v-model.number="stockDraft" type="number" min="0" step="1" class="w-20 rounded-md border border-gray-300 px-2 py-1 text-sm" />
                <button class="ml-1 text-xs text-blue-600" @click="saveStock(p)">保存</button>
                <button class="ml-1 text-xs text-gray-400" @click="editingId = null">取消</button>
              </template>
              <template v-else>{{ p.availableQty }}</template>
            </td>
            <td class="px-4 py-2">
              <span :class="['rounded-full px-2 py-0.5 text-xs', statusClass[p.status] || 'bg-gray-100 text-gray-500']">
                {{ statusText[p.status] || p.status }}
              </span>
            </td>
            <td class="px-4 py-2">
              <template v-if="p.status === 'listed'">
                <button v-if="editingId !== p.id" class="mr-2 text-xs text-blue-600" @click="startStock(p)">改可售量</button>
                <button class="text-xs text-red-500" @click="takeOffline(p)">下架</button>
              </template>
              <span v-else class="text-xs text-gray-300">—</span>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>