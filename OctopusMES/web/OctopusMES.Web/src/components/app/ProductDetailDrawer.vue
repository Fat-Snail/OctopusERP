<script setup lang="ts">
import { ref, watch } from 'vue'
import { getPlmProduct } from '@/api/plm-product'
import type { PlmProductSnapshot } from '@/api/plm-product/types'
import { X, ExternalLink } from '@lucide/vue'

const props = defineProps<{
  open: boolean
  productId: number | null
  title?: string
}>()
const emit = defineEmits<{ (e: 'close'): void }>()

const loading = ref(false)
const error = ref('')
const product = ref<PlmProductSnapshot | null>(null)

watch(
  () => [props.open, props.productId] as const,
  async ([open, id]) => {
    if (!open || !id) return
    loading.value = true
    error.value = ''
    product.value = null
    try {
      product.value = await getPlmProduct(id)
      if (!product.value) error.value = 'PLM 商品详情不可用（链路未配置或不可达）'
    } catch (e) {
      error.value = (e as Error).message || '加载失败'
    } finally {
      loading.value = false
    }
  },
  { immediate: true }
)

function openPlm() {
  if (product.value) window.open(product.value.plmUrl, '_blank')
}
</script>

<template>
  <div v-if="open" class="fixed inset-0 z-50 flex" @click.self="emit('close')">
    <div class="flex-1 bg-black/30" @click="emit('close')" />
    <aside class="w-[460px] max-w-[92vw] h-full overflow-y-auto bg-card border-l border-border shadow-xl">
      <header class="sticky top-0 bg-card border-b border-border px-5 py-4 flex items-center justify-between">
        <div>
          <p class="text-[11px] text-muted-foreground uppercase tracking-wide">PLM 商品详情</p>
          <h3 class="text-[15px] font-medium text-foreground">{{ title || product?.productName || '商品详情' }}</h3>
        </div>
        <div class="flex items-center gap-2">
          <button
            v-if="product"
            class="inline-flex items-center gap-1 text-[12px] text-primary hover:underline border-0 bg-transparent cursor-pointer"
            @click="openPlm"
          >
            在 PLM 打开 <ExternalLink :size="13" />
          </button>
          <button class="p-1 rounded text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="emit('close')">
            <X :size="18" />
          </button>
        </div>
      </header>

      <div v-if="loading" class="p-6 text-[13px] text-muted-foreground">加载中…</div>
      <div v-else-if="error" class="p-6 text-[13px] text-[var(--danger)]">{{ error }}</div>
      <div v-else-if="product" class="p-5 space-y-5">
        <div class="flex gap-4">
          <img
            v-if="product.mainImage"
            :src="product.mainImage"
            :alt="product.productName"
            class="w-20 h-20 rounded-lg object-cover border border-border bg-muted"
          />
          <div v-else class="w-20 h-20 rounded-lg border border-dashed border-border bg-muted flex items-center justify-center text-[11px] text-muted-foreground">无图</div>
          <div class="min-w-0">
            <p class="text-[14px] font-medium text-foreground">{{ product.productName }}</p>
            <p class="text-[11px] text-muted-foreground mt-1">{{ product.categoryName || '未分类' }} · {{ product.status }}</p>
            <p v-if="product.description" class="text-[12px] text-muted-foreground mt-2 line-clamp-3">{{ product.description }}</p>
          </div>
        </div>

        <section v-if="Object.keys(product.attributes).length">
          <h4 class="text-[12px] font-medium text-foreground mb-2">商品属性</h4>
          <div class="grid grid-cols-2 gap-2">
            <div v-for="(value, key) in product.attributes" :key="key" class="rounded-md bg-muted px-3 py-2">
              <p class="text-[10px] text-muted-foreground">{{ key }}</p>
              <p class="text-[12px] text-foreground break-all">{{ value }}</p>
            </div>
          </div>
        </section>

        <section>
          <h4 class="text-[12px] font-medium text-foreground mb-2">SKU 清单（{{ product.skus.length }}）</h4>
          <div class="space-y-2">
            <div v-for="sku in product.skus" :key="sku.skuId" class="rounded-md border border-border px-3 py-2">
              <div class="flex items-center justify-between">
                <span class="font-mono text-[12px] text-foreground">{{ sku.skuCode }}</span>
                <span class="text-[11px] text-muted-foreground">售价 ¥{{ sku.price }} / 成本 ¥{{ sku.costPrice ?? '—' }}</span>
              </div>
              <div class="mt-1 flex items-center gap-2 text-[11px] text-muted-foreground">
                <span>库存 {{ sku.stock }}</span>
                <span v-if="sku.barcode">· 条码 {{ sku.barcode }}</span>
              </div>
              <div v-if="Object.keys(sku.saleAttributes).length" class="mt-1 flex flex-wrap gap-1">
                <span v-for="(v, k) in sku.saleAttributes" :key="k" class="text-[10px] px-1.5 py-0.5 rounded bg-muted text-muted-foreground">{{ k }}: {{ v }}</span>
              </div>
            </div>
          </div>
        </section>

        <section v-if="product.styleCode || product.seasonCode || product.series || product.sourceChannel">
          <h4 class="text-[12px] font-medium text-foreground mb-2">扩展信息</h4>
          <dl class="grid grid-cols-2 gap-2 text-[12px]">
            <div v-if="product.styleCode"><dt class="text-muted-foreground text-[10px]">款号</dt><dd>{{ product.styleCode }}</dd></div>
            <div v-if="product.seasonCode"><dt class="text-muted-foreground text-[10px]">季节</dt><dd>{{ product.seasonCode }}</dd></div>
            <div v-if="product.series"><dt class="text-muted-foreground text-[10px]">系列</dt><dd>{{ product.series }}</dd></div>
            <div v-if="product.sourceChannel"><dt class="text-muted-foreground text-[10px]">来源</dt><dd>{{ product.sourceChannel }}</dd></div>
          </dl>
        </section>
      </div>
    </aside>
  </div>
</template>
