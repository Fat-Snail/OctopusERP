<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { listCatalog, type MallProduct } from '@/api/mall'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/retailFilterFields'

const items = ref<MallProduct[]>([])
const filter = useDynamicLocalCustomFilter({ rows: items, pageKey: 'retail:storefront', tabPath: '/mall' })
const { filteredRows, fields } = filter
const loading = ref(false)
const error = ref<string | null>(null)

async function load() {
  loading.value = true
  error.value = null
  try {
    items.value = await listCatalog()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    loading.value = false
  }
}

onMounted(load)
</script>

<template>
  <div class="mx-auto max-w-6xl px-5 py-6">
    <h1 class="mb-1 text-lg font-semibold">商城</h1>
    <p class="mb-4 text-xs text-gray-400">在售商品浏览（仅展示在售，可售量实时来自库存快照）。</p>

    <p v-if="error" class="mb-3 rounded-md bg-red-50 px-3 py-2 text-sm text-red-600">{{ error }}</p>
    <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    <p v-if="loading" class="text-sm text-gray-400">加载中…</p>
    <p v-else-if="!filteredRows.length" class="text-sm text-gray-400">暂无在售商品</p>

    <div v-else class="grid grid-cols-2 gap-4 md:grid-cols-4">
      <div v-for="p in filteredRows" :key="p.id" class="overflow-hidden rounded-lg border border-gray-200 bg-white">
        <div class="flex h-36 items-center justify-center bg-gray-50">
          <img v-if="p.mainImage" :src="p.mainImage" alt="" class="h-full w-full object-cover" />
          <span v-else class="text-xs text-gray-300">无图</span>
        </div>
        <div class="p-3">
          <div class="truncate text-sm font-medium" :title="p.name">{{ p.name }}</div>
          <div class="mt-1 flex items-center justify-between">
            <span class="text-base font-semibold text-red-500">¥{{ p.price }}</span>
            <span class="text-xs text-gray-400">可售 {{ p.availableQty }}</span>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>