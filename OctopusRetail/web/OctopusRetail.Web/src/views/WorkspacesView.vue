<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { roleLabel, tenantNoun, tenantTypeLabel } from '@/lib/tenant'
import { createTenant } from '@/api/workspace'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/retailFilterFields'

const workspace = useWorkspaceStore()
const workspaces = computed(() => workspace.workspaces)
const filter = useDynamicLocalCustomFilter({ rows: workspaces, pageKey: 'retail:workspaces', tabPath: '/workspaces' })
const { filteredRows, fields } = filter

const form = reactive({ name: '', code: '', type: 'store' })
const creating = ref(false)
const createError = ref<string | null>(null)
const createNotice = ref<string | null>(null)

const types = [
  { value: 'store', label: '门店' },
  { value: 'company', label: '公司' },
  { value: 'subsidiary', label: '子公司' },
]

function deriveCode(name: string): string {
  return (name || '').toLowerCase().replace(/[^a-z0-9_-]/g, '').slice(0, 32)
}

async function submitCreate() {
  createError.value = null
  createNotice.value = null
  const name = form.name.trim()
  const code = (form.code || deriveCode(name)).trim()
  if (!name) { createError.value = '请填写组织名称'; return }
  if (!/^[a-zA-Z0-9_-]{2,32}$/.test(code)) {
    createError.value = '编码需为字母/数字/下划线/连字符，2-32 位'
    return
  }
  creating.value = true
  try {
    const res = await createTenant({ tenantCode: code, tenantName: name, tenantType: form.type })
    form.name = ''
    form.code = ''
    createNotice.value =
      `已创建组织「${res.tenantName}」。请点右上角「退出」重新登录，即可进入该组织并使用商城。` +
      (res.groupSynced ? '' : '（组织组同步稍后完成，若暂进不去请稍后再重新登录）')
  } catch (e) {
    createError.value = e instanceof Error ? e.message : String(e)
  } finally {
    creating.value = false
  }
}
</script>

<template>
  <div class="mx-auto max-w-4xl p-6">
    <h1 class="text-lg font-semibold">我的工作空间</h1>
    <p class="mt-1 text-sm text-gray-500">
      一个账号可以同时属于多个组织。切换后，所有后续请求都会携带该组织（租户）的上下文。
    </p>

    <!-- 身份信息：被邀请加入的人登录后先看清"我是谁、我属于哪些组织" -->
    <div
      v-if="workspace.identity"
      class="mt-4 flex flex-wrap items-center gap-x-6 gap-y-1 rounded-lg border bg-white px-4 py-3 text-sm"
    >
      <div>
        <span class="text-gray-400">当前账号</span>
        <span class="ml-2 font-medium">{{ workspace.identity.displayName || workspace.identity.userName }}</span>
      </div>
      <div>
        <span class="text-gray-400">用户名</span>
        <span class="ml-2">{{ workspace.identity.userName }}</span>
      </div>
      <div>
        <span class="text-gray-400">可进入组织</span>
        <span class="ml-2">{{ workspace.identity.availableTenants?.length ?? 0 }} 个</span>
      </div>
    </div>

    <p v-if="workspace.loading" class="mt-6 text-sm text-gray-400">加载中…</p>
    <p v-else-if="workspace.error" class="mt-6 text-sm text-red-600">{{ workspace.error }}</p>

    <div v-else-if="!workspace.hasWorkspaces" class="mt-6 rounded-lg border border-dashed border-gray-300 p-6">
      <p class="text-center text-sm text-gray-500">你还没有加入任何组织。</p>
      <p class="mt-1 text-center text-xs text-gray-400">
        自己开一个（你是 owner），或让管理员给你发邀请链接。
      </p>

      <form class="mx-auto mt-4 max-w-md space-y-2" @submit.prevent="submitCreate">
        <input
          v-model="form.name"
          placeholder="组织名称，如 上海南京路店"
          class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm"
        />
        <div class="flex gap-2">
          <input
            v-model="form.code"
            placeholder="组织编码（可留空自动生成）"
            class="w-full rounded-md border border-gray-300 px-3 py-1.5 text-sm"
          />
          <select v-model="form.type" class="rounded-md border border-gray-300 px-2 py-1.5 text-sm">
            <option v-for="t in types" :key="t.value" :value="t.value">{{ t.label }}</option>
          </select>
        </div>
        <p v-if="createError" class="text-xs text-red-600">{{ createError }}</p>
        <p v-if="createNotice" class="text-xs text-green-700">{{ createNotice }}</p>
        <button
          type="submit"
          :disabled="creating"
          class="w-full rounded-md bg-blue-600 px-4 py-2 text-sm text-white hover:bg-blue-700 disabled:opacity-60"
        >
          {{ creating ? '创建中…' : '创建组织（我当店长）' }}
        </button>
      </form>
    </div>

    <template v-else>
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
      <ul class="mt-6 space-y-3">
      <li
        v-for="w in filteredRows"
        :key="w.tenantId"
        class="flex items-center justify-between rounded-lg border bg-white px-4 py-3"
        :class="w.tenantId === workspace.activeTenantId ? 'border-blue-400' : 'border-gray-200'"
      >
        <div>
          <div class="flex items-center gap-2">
            <span class="font-medium">{{ w.tenantName }}</span>
            <span class="rounded bg-gray-100 px-2 py-0.5 text-xs text-gray-600">
              {{ tenantTypeLabel(w.tenantType) }}
            </span>
            <span
              v-if="w.tenantId === workspace.activeTenantId"
              class="rounded bg-blue-50 px-2 py-0.5 text-xs text-blue-600"
            >
              当前
            </span>
          </div>
          <div class="mt-1 text-xs text-gray-400">
            {{ w.tenantId }} · 角色 {{ roleLabel(w.role) }}
          </div>
        </div>

        <button
          v-if="w.tenantId !== workspace.activeTenantId"
          class="rounded-md border border-gray-300 px-3 py-1.5 text-sm hover:bg-gray-50"
          @click="workspace.switchTo(w.tenantId)"
        >
          切换到此{{ tenantNoun(w.tenantType) }}
        </button>
      </li>
      </ul>
    </template>
  </div>
</template>
