<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { ClipboardCheck } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getQcOrders, gradeOrder, relistOrder } from '@/api/qc'
import type { QcOrder } from '@/api/qc'
import { GRADE_LABEL } from '@/api/qc'

const rows = ref<QcOrder[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-qc-qcorderview', tabPath: '/qc' })
const loading = ref(false)
const errorMsg = ref('')
const status = ref('')

async function loadData() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = (await getQcOrders(status.value || undefined)).rows }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败'; rows.value = [] }
  finally { loading.value = false }
}
onMounted(loadData)

async function doGrade(row: QcOrder, grade: string) {
  try { await gradeOrder(row.qcOrderId, grade, ''); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '分级失败' }
}
async function doRelist(row: QcOrder) {
  try { await relistOrder(row.qcOrderId); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '二次上架失败' }
}
</script>

<template>
  <div>
    <PageHeader title="退货质检分级" sub="可再售 / 换标 / 维修 / 报废四级回写库存状态">
      <template #actions>
        <select v-model="status" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground" @change="loadData">
          <option value="">全部状态</option>
          <option value="pending">待分级</option>
          <option value="graded">已分级</option>
          <option value="relisted">已上架</option>
        </select>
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
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">质检单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">RMA</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">商品</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">数量</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">分级</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.qcOrderId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.qcNo }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.rmaNo || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.productName }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.quantity }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.grade ? GRADE_LABEL[row.grade] || row.grade : '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.status }}</td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="row.status === 'pending'" class="flex justify-end gap-1">
                  <button v-for="(label, key) in GRADE_LABEL" :key="key"
                    class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer hover:border-primary/40"
                    @click="doGrade(row, key)">{{ label }}</button>
                </div>
                <button v-else-if="row.status === 'graded' && (row.grade === 'relabel' || row.grade === 'repair')"
                  class="inline-flex items-center gap-1 px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer"
                  @click="doRelist(row)"><ClipboardCheck :size="12" />二次上架</button>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
