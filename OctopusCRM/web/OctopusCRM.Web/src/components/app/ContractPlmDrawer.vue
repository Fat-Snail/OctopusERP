<script setup lang="ts">
import { ref, watch } from 'vue'
import { X, ExternalLink } from '@lucide/vue'
import { getContractPlmProducts, type ContractPlmResult } from '@/api/contract'

const props = defineProps<{ open: boolean; contractId: number | null }>()
const emit = defineEmits<{ (e: 'close'): void }>()

const loading = ref(false)
const error = ref('')
const data = ref<ContractPlmResult | null>(null)

watch(
  () => [props.open, props.contractId] as const,
  async ([open, id]) => {
    if (!open || !id) return
    loading.value = true
    error.value = ''
    data.value = null
    try {
      data.value = await getContractPlmProducts(id)
    } catch (e) {
      error.value = (e as Error).message || '加载失败'
    } finally {
      loading.value = false
    }
  },
  { immediate: true }
)
</script>

<template>
  <div v-if="open" class="fixed inset-0 z-50 flex" @click.self="emit('close')">
    <div class="flex-1 bg-black/30" @click="emit('close')" />
    <aside class="w-[520px] max-w-[94vw] h-full overflow-y-auto bg-card border-l border-border shadow-xl">
      <header class="sticky top-0 bg-card border-b border-border px-5 py-4 flex items-center justify-between">
        <div>
          <p class="text-[11px] text-muted-foreground uppercase tracking-wide">合同商品 · PLM 主数据</p>
          <h3 class="text-[15px] font-medium text-foreground">{{ data?.title || '商品详情' }}</h3>
        </div>
        <button class="p-1 rounded text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="emit('close')">
          <X :size="18" />
        </button>
      </header>

      <div v-if="loading" class="p-6 text-[13px] text-muted-foreground">加载中…</div>
      <div v-else-if="error" class="p-6 text-[13px] text-[var(--danger)]">{{ error }}</div>
      <template v-else-if="data">
        <div class="px-5 py-3 text-[11px] text-muted-foreground">
          {{ data.contractCode }} · 共 {{ data.items.length }} 项 ·
          {{ data.plmAvailable ? 'PLM 主数据已关联' : 'PLM 链路未配置或不可达，仅显示本地快照' }}
        </div>
        <div class="px-5 pb-6 space-y-3">
          <article v-for="item in data.items" :key="item.itemId" class="rounded-lg border border-border p-3">
            <div class="flex items-start justify-between gap-3">
              <div class="min-w-0">
                <p class="text-[13px] font-medium text-foreground">{{ item.productName }}</p>
                <p class="text-[11px] text-muted-foreground mt-0.5">
                  {{ item.quantity }} {{ item.unit || '' }} · ¥{{ item.unitPrice }} · 小计 ¥{{ item.amount }}
                </p>
              </div>
              <a
                v-if="item.plmProductId"
                :href="`http://localhost:5175/product/detail?id=${item.plmProductId}`"
                target="_blank"
                class="inline-flex items-center gap-1 text-[11px] text-primary hover:underline shrink-0"
              >
                PLM <ExternalLink :size="12" />
              </a>
            </div>
            <template v-if="item.product">
              <p class="text-[11px] text-muted-foreground mt-2">
                {{ item.product.categoryName || '未分类' }} · {{ item.product.status }}
              </p>
              <div class="mt-2 flex flex-wrap gap-1.5">
                <span
                  v-for="sku in item.product.skus"
                  :key="sku.skuId"
                  class="text-[10px] px-1.5 py-0.5 rounded bg-muted text-muted-foreground"
                >
                  {{ sku.skuCode }} · 库存 {{ sku.stock }} · ¥{{ sku.price }}
                </span>
              </div>
            </template>
            <p v-else class="text-[11px] text-muted-foreground mt-2">PLM 详情暂不可用，显示合同本地快照</p>
          </article>
        </div>
      </template>
    </aside>
  </div>
</template>
