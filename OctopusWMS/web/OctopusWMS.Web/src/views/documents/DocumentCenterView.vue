<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Search, FileText, Download } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { searchDocuments, archiveCustomsDoc, archiveLabel, downloadDocument } from '@/api/documents'
import type { WmsDocument } from '@/api/documents/types'
import { DOC_TYPE_LABEL } from '@/api/documents/types'

const rows = ref<WmsDocument[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-documents-documentcenterview', tabPath: '/documents' })
const loading = ref(false)
const errorMsg = ref('')
const docType = ref('')
const refNo = ref('')
const keyword = ref('')
const archiveId = ref(0)

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await searchDocuments({
      docType: docType.value || undefined,
      refNo: refNo.value || undefined,
      keyword: keyword.value || undefined,
    })
    rows.value = result.rows
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally {
    loading.value = false
  }
}
onMounted(loadData)

function reset() { docType.value = ''; refNo.value = ''; keyword.value = ''; loadData() }

async function doArchive(kind: 'customs' | 'label', id: number) {
  errorMsg.value = ''
  try {
    if (kind === 'customs') await archiveCustomsDoc(id)
    else await archiveLabel(id)
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '归档失败'
  }
}

async function doDownload(doc: WmsDocument) {
  try {
    const d = await downloadDocument(doc.documentId)
    window.open(d.fileUrl, '_blank')
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '下载失败'
  }
}
</script>

<template>
  <div>
    <PageHeader title="单据文档中心" sub="发票 / 装箱单 / 报关单 / 面单 / 质检报告统一归档与检索">
      <template #actions>
        <div class="flex gap-2">
          <input v-model.number="archiveId" type="number" placeholder="单据ID" class="h-[var(--row-h)] w-24 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="doArchive('customs', archiveId)">归档报关单</button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="doArchive('label', archiveId)">归档面单</button>
        </div>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <select v-model="docType" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground" @change="loadData">
          <option value="">全部类型</option>
          <option v-for="(label, key) in DOC_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <input v-model="refNo" type="text" placeholder="业务单号" class="h-[var(--row-h)] w-40 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @keyup.enter="loadData" />
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input v-model="keyword" type="text" placeholder="文档号 / 文件名 / 标签" class="h-[var(--row-h)] w-64 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @keyup.enter="loadData" />
        </div>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="reset">重置</button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">文档号</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">类型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">业务单号</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">文件名</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">国家</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">归档时间</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.documentId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.docNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ DOC_TYPE_LABEL[row.docType] || row.docType }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.refNo || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.fileName }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.countryCode || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.archivedAt?.slice(0, 10) || '—' }}</td>
              <td class="px-3 py-2.5 text-right">
                <button class="inline-flex items-center gap-1 px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer hover:border-primary/40" @click="doDownload(row)">
                  <Download :size="12" /> 下载
                </button>
              </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
