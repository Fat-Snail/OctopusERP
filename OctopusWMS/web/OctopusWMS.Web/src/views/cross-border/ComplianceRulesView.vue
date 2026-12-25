<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import DataTable from './DataTable.vue'
import { getComplianceRules, upsertComplianceRule } from '@/api/cross-border'
import type { ComplianceRule } from '@/api/cross-border/types'

const rows = ref<ComplianceRule[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-compliancerulesview', tabPath: '/compliance/rules' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getComplianceRules() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function toggleAll() {
  const active = rows.value.some(r => r.isActive === '0')
  try {
    await Promise.all(rows.value.map(r => upsertComplianceRule({ ...r, isActive: active ? '1' : '0' })))
    await load()
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '保存失败' }
}
</script>

<template>
  <div>
    <PageHeader title="禁限运规则" sub="申报要素与电池 / 液体 / 品牌侵权校验规则">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="toggleAll">切换全部启用</button>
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
    { key: 'ruleId', label: 'ID', mono: false }, { key: 'ruleCode', label: '规则编码', mono: true },
    { key: 'ruleType', label: '类型', mono: false }, { key: 'keyword', label: '关键词', mono: false },
    { key: 'destinationCountry', label: '目的国', mono: false }, { key: 'action', label: '动作', mono: false },
    { key: 'message', label: '提示', mono: false }, { key: 'isActive', label: '启用', mono: false },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.ruleId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'ruleId', label: 'ID', mono: false }, { key: 'ruleCode', label: '规则编码', mono: true },
    { key: 'ruleType', label: '类型', mono: false }, { key: 'keyword', label: '关键词', mono: false },
    { key: 'destinationCountry', label: '目的国', mono: false }, { key: 'action', label: '动作', mono: false },
    { key: 'message', label: '提示', mono: false }, { key: 'isActive', label: '启用', mono: false },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key as keyof typeof row] ?? '—' }}</td>
              
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'ruleId', label: 'ID', mono: false }, { key: 'ruleCode', label: '规则编码', mono: true },
    { key: 'ruleType', label: '类型', mono: false }, { key: 'keyword', label: '关键词', mono: false },
    { key: 'destinationCountry', label: '目的国', mono: false }, { key: 'action', label: '动作', mono: false },
    { key: 'message', label: '提示', mono: false }, { key: 'isActive', label: '启用', mono: false },
  ].length + (0)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
