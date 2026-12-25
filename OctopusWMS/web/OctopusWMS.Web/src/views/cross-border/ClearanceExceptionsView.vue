<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import DataTable from './DataTable.vue'
import { getClearanceExceptions, resolveClearanceException } from '@/api/cross-border'
import type { ClearanceException } from '@/api/cross-border/types'

const rows = ref<ClearanceException[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-clearanceexceptionsview', tabPath: '/customs-clearance/exceptions' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getClearanceExceptions() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function resolve(row: ClearanceException) {
  const handler = window.prompt('处理人', 'ops')?.trim()
  if (!handler) return
  const resolution = window.prompt('处理结果', '已协调放行')?.trim()
  if (!resolution) return
  try { await resolveClearanceException(row.exceptionId, handler, resolution); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '处理失败' }
}
</script>

<template>
  <div>
    <PageHeader title="清关异常单" sub="扣关 / 查验异常的处理记录与闭环">
      <template #actions>
        
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="load">刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th v-for="c in [
    { key: 'exceptionId', label: 'ID', mono: false }, { key: 'clearanceId', label: '清关单ID', mono: false },
    { key: 'exceptionType', label: '异常类型', mono: false }, { key: 'description', label: '描述', mono: false },
    { key: 'severity', label: '级别', mono: false }, { key: 'status', label: '状态', mono: false },
    { key: 'handler', label: '处理人', mono: false }, { key: 'resolution', label: '处理结果', mono: false },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.exceptionId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'exceptionId', label: 'ID', mono: false }, { key: 'clearanceId', label: '清关单ID', mono: false },
    { key: 'exceptionType', label: '异常类型', mono: false }, { key: 'description', label: '描述', mono: false },
    { key: 'severity', label: '级别', mono: false }, { key: 'status', label: '状态', mono: false },
    { key: 'handler', label: '处理人', mono: false }, { key: 'resolution', label: '处理结果', mono: false },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key as keyof typeof row] ?? '—' }}</td>
              <td class="px-3 py-2.5 text-right text-[12px]">
                  <button v-if="row.status === 'open'" class="text-primary cursor-pointer border-0 bg-transparent" @click="resolve(row as ClearanceException)">处理</button>
                  <span v-else class="text-muted-foreground">已闭环</span>
                </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'exceptionId', label: 'ID', mono: false }, { key: 'clearanceId', label: '清关单ID', mono: false },
    { key: 'exceptionType', label: '异常类型', mono: false }, { key: 'description', label: '描述', mono: false },
    { key: 'severity', label: '级别', mono: false }, { key: 'status', label: '状态', mono: false },
    { key: 'handler', label: '处理人', mono: false }, { key: 'resolution', label: '处理结果', mono: false },
  ].length + (1)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
