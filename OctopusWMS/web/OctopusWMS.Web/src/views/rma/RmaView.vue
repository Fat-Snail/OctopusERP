<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import {
  getRmas, appoint, receive, generateImportDoc,
  RETURN_MODE_LABEL, IMPORT_DOC_MODES, type Rma,
} from '@/api/rma'

const rows = ref<Rma[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows, pageKey: 'wms-rma', tabPath: '/rma' })
const loading = ref(false)
const errorMsg = ref('')
const status = ref('')

async function load() {
  loading.value = true
  errorMsg.value = ''
  try {
    const r = await getRmas(status.value || undefined)
    rows.value = r.rows
  } catch (e: any) {
    errorMsg.value = e?.message || '加载失败'
  } finally {
    loading.value = false
  }
}

async function doAppoint(r: Rma) {
  try {
    await appoint(r.rmaId, new Date(Date.now() + 86400000).toISOString(), r.carrier || 'DHL', r.returnTrackingNo || '')
    await load()
  } catch (e: any) { errorMsg.value = e?.message || '预约失败' }
}

async function doReceive(r: Rma) {
  try {
    await receive(r.rmaId, r.quantity)
    await load()
  } catch (e: any) { errorMsg.value = e?.message || '入库失败' }
}

async function doImportDoc(r: Rma) {
  try {
    await generateImportDoc(r.rmaId)
    await load()
  } catch (e: any) { errorMsg.value = e?.message || '报关单生成失败' }
}

onMounted(load)
</script>

<template>
  <div class="page">
    <div class="toolbar">
      <div>
        <h2>跨境退货授权 RMA</h2>
        <p class="hint">海外仓本地退货地址与预约；退货入库过账到 return 库存（非可售），后续由退货质检分级决定二次上架。</p>
      </div>
      <div class="actions">
        <select v-model="status" @change="load">
          <option value="">全部状态</option>
          <option value="estimated">待预约</option>
          <option value="appointed">已预约</option>
          <option value="shipped">已寄出</option>
          <option value="received">已入库</option>
          <option value="closed">已关闭</option>
        </select>
        <button @click="load" :disabled="loading">刷新</button>
      </div>
    </div>

    <div v-if="errorMsg" class="error">{{ errorMsg }}</div>

          <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
<div class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>RMA 单号</th><th>售后单</th><th>原出库单</th><th>商品</th><th>数量</th>
            <th>退货方式</th><th>退货仓</th><th>状态</th><th>预约</th><th>入库单</th><th>操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="r in filteredRows" :key="r.rmaId">
            <td>{{ r.rmaNo }}</td>
            <td>{{ r.afterSaleNo || '—' }}</td>
            <td>{{ r.originalOutboundCode || '—' }}</td>
            <td>{{ r.productName }} <span class="muted">{{ r.skuCode }}</span></td>
            <td class="num">{{ r.quantity }}</td>
            <td><span class="tag">{{ RETURN_MODE_LABEL[r.returnMode] || r.returnMode }}</span></td>
            <td>{{ r.returnCountryCode }}</td>
            <td><span class="tag">{{ r.status }}</span></td>
            <td>{{ r.appointmentAt ? new Date(r.appointmentAt).toLocaleString() : '—' }}</td>
            <td>{{ r.inboundCode || (r.returnMode === 'refund_only' ? '仅退款无入库' : '—') }}</td>
            <td class="ops">
              <button v-if="r.status === 'estimated'" @click="doAppoint(r)">预约</button>
              <button v-if="['appointed', 'shipped'].includes(r.status) && r.returnMode !== 'refund_only'" @click="doReceive(r)">退货入库</button>
              <button v-if="IMPORT_DOC_MODES.includes(r.returnMode) && !r.importCustomsDocId" @click="doImportDoc(r)">进口报关单</button>
              <span v-if="r.importCustomsDocId" class="muted">报关单已生成</span>
              <span v-if="['received', 'closed'].includes(r.status)" class="muted">已完成</span>
            </td>
          </tr>
          <tr v-if="filteredRows.length === 0">
            <td colspan="11" class="empty">暂无 RMA 记录</td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.page { padding: 16px; }
.toolbar { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; }
.hint { color: #888; font-size: 12px; max-width: 720px; margin: 4px 0 0; }
.actions { display: flex; gap: 8px; flex-shrink: 0; }
button, select { padding: 6px 12px; border: 1px solid #d0d7de; border-radius: 4px; background: #fff; cursor: pointer; font-size: 12px; }
.error { margin-top: 12px; padding: 8px 12px; background: #fff2f0; color: #cf1322; border-radius: 4px; }
.table-wrap { margin-top: 16px; overflow-x: auto; }
table { width: 100%; border-collapse: collapse; font-size: 13px; }
th, td { padding: 8px 10px; border-bottom: 1px solid #f0f0f0; text-align: left; white-space: nowrap; }
th { background: #fafafa; color: #555; }
.num { text-align: right; font-variant-numeric: tabular-nums; }
.muted { color: #aaa; font-size: 11px; }
.tag { padding: 2px 6px; border: 1px solid #d9d9d9; border-radius: 3px; font-size: 11px; color: #666; }
.ops button { padding: 4px 8px; color: #1677ff; }
.empty { text-align: center; color: #aaa; padding: 24px; }
</style>
