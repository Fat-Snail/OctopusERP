<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import DataTable from './DataTable.vue'
import { getCustomsDocuments, archiveCustomsDocument } from '@/api/cross-border'
import type { CustomsDocument } from '@/api/cross-border/types'

const rows = ref<CustomsDocument[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-customsdocumentsview', tabPath: '/customs-documents' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getCustomsDocuments() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function archive(row: CustomsDocument) {
  try { await archiveCustomsDocument(row.docId); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '归档失败' }
}
</script>

<template>
  <div>
    <PageHeader title="报关报检单据" sub="报关单 / 商业发票 / 装箱单 / 原产地证，生成与归档">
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
    { key: 'docId', label: 'ID', mono: false }, { key: 'docNo', label: '单据号', mono: true },
    { key: 'docType', label: '类型', mono: false }, { key: 'customsRegime', label: '监管方式', mono: false },
    { key: 'destinationCountry', label: '目的国', mono: false }, { key: 'status', label: '状态', mono: false },
    { key: 'createdAt', label: '创建时间', mono: false },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.docId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'docId', label: 'ID', mono: false }, { key: 'docNo', label: '单据号', mono: true },
    { key: 'docType', label: '类型', mono: false }, { key: 'customsRegime', label: '监管方式', mono: false },
    { key: 'destinationCountry', label: '目的国', mono: false }, { key: 'status', label: '状态', mono: false },
    { key: 'createdAt', label: '创建时间', mono: false },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key as keyof typeof row] ?? '—' }}</td>
              <td class="px-3 py-2.5 text-right text-[12px]">
                  <button v-if="row.status !== 'archived'" class="text-primary cursor-pointer border-0 bg-transparent" @click="archive(row as CustomsDocument)">归档</button>
                  <span v-else class="text-muted-foreground">已归档</span>
                </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'docId', label: 'ID', mono: false }, { key: 'docNo', label: '单据号', mono: true },
    { key: 'docType', label: '类型', mono: false }, { key: 'customsRegime', label: '监管方式', mono: false },
    { key: 'destinationCountry', label: '目的国', mono: false }, { key: 'status', label: '状态', mono: false },
    { key: 'createdAt', label: '创建时间', mono: false },
  ].length + (1)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
