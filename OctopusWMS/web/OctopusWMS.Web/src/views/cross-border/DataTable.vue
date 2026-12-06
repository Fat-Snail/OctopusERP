<script setup lang="ts">
/** 跨境扩展栏目通用表格：列定义 + 行数据，空态/加载态统一管理。 */
interface Column { key: string; label: string; mono?: boolean; align?: 'left' | 'right' }
const props = defineProps<{
  columns: Column[]
  rows: Record<string, unknown>[]
  loading?: boolean
  emptyText?: string
  rowKey: string
}>()
function cell(row: Record<string, unknown>, col: Column): string {
  const v = row[col.key]
  return v === null || v === undefined ? '—' : String(v)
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
            :class="[c.align === 'right' ? 'text-right' : 'text-left', c.mono ? 'font-mono-tnum' : '']">{{ cell(row, c) }}</td>
        </tr>
        <tr v-if="rows.length === 0"><td :colspan="columns.length" class="text-center py-12 text-[13px] text-muted-foreground">{{ emptyText || '暂无数据' }}</td></tr>
      </tbody>
    </table>
  </div>
</template>
