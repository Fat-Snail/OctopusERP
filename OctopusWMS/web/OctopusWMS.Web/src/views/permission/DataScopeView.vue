<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { useWmsPermsStore } from '@/store/modules/wmsPerms'
import { Shield } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getScopes, upsertScope, deleteScope, getEffectiveScope } from '@/api/permission'
import type { EffectiveScope, UserScope } from '@/api/permission'

// 数据范围配置本身就是提权入口（wms:scope:manage），仅 admin。
const perms = useWmsPermsStore()

const rows = ref<UserScope[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-permission-datascopeview', tabPath: '/permissions' })
const effective = ref<EffectiveScope | null>(null)
const loading = ref(false)
const errorMsg = ref('')
const userId = ref<number | undefined>(undefined)
const form = ref({ umcUserId: 0, scopeType: 'allow', ownerId: undefined as number | undefined, countryCode: '', warehouseId: undefined as number | undefined })

async function loadData() {
  loading.value = true; errorMsg.value = ''
  try {
    rows.value = (await getScopes(userId.value)).rows
    effective.value = await getEffectiveScope(userId.value)
  }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败'; rows.value = [] }
  finally { loading.value = false }
}
onMounted(loadData)

async function doSave() {
  try { await upsertScope({ ...form.value }); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '保存失败' }
}
async function doDelete(id: number) {
  try { await deleteScope(id); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '删除失败' }
}
</script>

<template>
  <div>
    <PageHeader title="数据权限范围" sub="按用户授予货主 / 国家 / 仓 / 店铺维度的数据访问范围">
      <template #actions>
        <div class="flex items-center gap-2">
          <input v-model.number="userId" type="number" placeholder="用户ID筛选" class="h-[var(--row-h)] w-32 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @keyup.enter="loadData" />
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="loadData">查询</button>
        </div>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div v-if="effective" class="rounded-[var(--radius-lg)] border border-border bg-card px-4 py-3 text-[12px]">
        <div class="flex flex-wrap items-center gap-2">
          <span class="font-medium text-foreground">当前生效范围</span>
          <span
            class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium"
            :class="effective.restricted ? 'bg-primary-soft text-primary-soft-fg' : 'bg-muted text-muted-foreground'"
          >{{ effective.restricted ? '已配置（仅诊断，不拦截）' : '未配置 = 全量可见' }}</span>
          <span v-if="effective.userId" class="text-muted-foreground">用户 #{{ effective.userId }}</span>
        </div>
        <div v-if="effective.restricted" class="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-muted-foreground">
          <span>允许货主：{{ effective.allow.owners.length ? effective.allow.owners.join(', ') : '—' }}</span>
          <span>允许国家：{{ effective.allow.countries.length ? effective.allow.countries.join(', ') : '—' }}</span>
          <span>允许仓：{{ effective.allow.warehouses.length ? effective.allow.warehouses.join(', ') : '—' }}</span>
          <span>拒绝货主：{{ effective.deny.owners.length ? effective.deny.owners.join(', ') : '—' }}</span>
        </div>
        <p class="mt-1 text-[11px] text-muted-foreground">{{ effective.note }}</p>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4 flex flex-wrap items-end gap-3">
        <div><div class="text-[11px] text-muted-foreground mb-1">用户 ID</div><input v-model.number="form.umcUserId" type="number" class="h-[var(--row-h)] w-24 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" /></div>
        <div><div class="text-[11px] text-muted-foreground mb-1">范围类型</div><select v-model="form.scopeType" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px] text-foreground"><option value="allow">允许</option><option value="deny">拒绝</option></select></div>
        <div><div class="text-[11px] text-muted-foreground mb-1">货主 ID</div><input v-model.number="form.ownerId" type="number" placeholder="可选" class="h-[var(--row-h)] w-24 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" /></div>
        <div><div class="text-[11px] text-muted-foreground mb-1">国家</div><input v-model="form.countryCode" type="text" placeholder="可选" maxlength="2" class="h-[var(--row-h)] w-20 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" /></div>
        <div><div class="text-[11px] text-muted-foreground mb-1">仓库 ID</div><input v-model.number="form.warehouseId" type="number" placeholder="可选" class="h-[var(--row-h)] w-24 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" /></div>
        <button v-if="perms.hasPerm('wms:scope:manage')" class="h-[var(--row-h)] px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="doSave">新增范围</button>
      </div>

      <div class="text-[12px] text-muted-foreground flex items-center gap-1"><Shield :size="13" />未配置任何范围的用户默认可见全部数据；配置后仅可见显式授权的货主。</div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">ID</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">用户</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">类型</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">货主</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">国家</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">仓库</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="r in filteredRows" :key="r.scopeId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ r.scopeId }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ r.umcUserId }}</td>
              <td class="px-3 py-2.5 text-[12px]" :class="r.scopeType === 'allow' ? 'text-[var(--success)]' : 'text-[var(--danger)]'">{{ r.scopeType === 'allow' ? '允许' : '拒绝' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ r.ownerId ?? '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ r.countryCode || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ r.warehouseId ?? '—' }}</td>
              <td class="px-3 py-2.5 text-right"><button v-if="perms.hasPerm('wms:scope:manage')" class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="doDelete(r.scopeId)">删除</button><span v-else class="text-[12px] text-muted-foreground">—</span></td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据权限范围</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
