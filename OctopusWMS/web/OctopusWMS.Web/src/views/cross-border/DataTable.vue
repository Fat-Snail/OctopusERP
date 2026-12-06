<script setup lang="ts">
/** 跨境扩展栏目通用表格：列定义 + 行数据，空态/加载态统一管理。 */
interface Column { key: string; label: string; mono?: boolean; align?: 'left' | 'right' }
const props = defineProps<{
  columns: Column[]
  rows: Record<string, unknown>[]
  loading?: boolean
  emptyText?: string
  rowKey: string
  /** V2 P2：指定「商品名」列，点击可打开 PLM 商品详情抽屉 */
  productColumn?: string
  /** 商品 ID 字段名，默认 plmProductId */
  productIdKey?: string
}>()

const emit = defineEmits<{ (e: 'open-product', id: number, name: string): void }>()

function cell(row: Record<string, unknown>, col: Column): string {
  const v = row[col.key]
  return v === null || v === undefined ? '—' : String(v)
}

function productId(row: Record<string, unknown>): number | null {
  const raw = row[props.productIdKey || 'plmProductId']
  return typeof raw === 'number' && raw > 0 ? raw : null
}

function openProduct(row: Record<string, unknown>, col: Column) {
  const id = productId(row)
  if (!id) return
  emit('open-product', id, String(row[col.key] ?? ''))
}
</script>

<template>
  <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
    <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
    <table v-else class="w-full border-collapse">
      <thead><tr class="bg-[var(--subtle)]">
        <th v-for="c in columns" :key="c.key"
          class="text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border"
          :class="c.align === 'right' ? 'text-right' : 'text-left'">{{ c.label }}</th>
      </tr></thead>
      <tbody>
        <tr v-for="row in rows" :key="String(row[rowKey])" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
          <td v-for="c in columns" :key="c.key"
            class="px-3 py-2.5 text-[12px] text-foreground"
            :class="[c.align === 'right' ? 'text-right' : 'text-left', c.mono ? 'font-mono-tnum' : '']">
            <button
              v-if="c.key === productColumn && productId(row)"
              class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0 text-[12px]"
              @click="openProduct(row, c)"
            >{{ cell(row, c) }}</button>
            <span v-else>{{ cell(row, c) }}</span>
          </td>
        </tr>
        <tr v-if="rows.length === 0"><td :colspan="columns.length" class="text-center py-12 text-[13px] text-muted-foreground">{{ emptyText || '暂无数据' }}</td></tr>
      </tbody>
    </table>
  </div>
</template>
