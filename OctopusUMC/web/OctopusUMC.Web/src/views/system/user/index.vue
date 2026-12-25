<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/umcFilterFields'
import { ref, reactive, onMounted } from 'vue'
import { Search, RefreshCw, Plus, Trash2, Edit, KeyRound, Download, Upload } from '@lucide/vue'
import { get, post, put, del } from '@/utils/http'
import type { UserResponse, DeptResponse, RoleResponse, PostResponse } from '@/api/system/types'
import type { PagedResult } from '@/api/types'
import Badge from '@/components/ui/badge.vue'
import { Dialog, DialogContent, DialogHeader, DialogTitle, DialogFooter } from '@/components/ui/dialog'
import { useUserStore } from '@/store/modules/user'

const userStore = useUserStore()

const loading = ref(false)
const submitting = ref(false)
const users = ref<UserResponse[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: users, pageKey: 'umc-user', tabPath: '/system/user' })
const total = ref(0)
const selectedIds = ref<number[]>([])
const deptTree = ref<DeptResponse[]>([])
const roles = ref<RoleResponse[]>([])
const posts = ref<PostResponse[]>([])
const dialogOpen = ref(false)
const resetPwdOpen = ref(false)
const pwdError = ref('')
const isEdit = ref(false)
const submitError = ref('')

interface UserForm {
  userId?: number
  userName: string
  nickName: string
  email: string
  phoneNumber: string
  sex: string
  password: string
  deptIds: number[]
  postIds: number[]
  roleIds: number[]
  status: 0 | 1
  remark: string
  userType: string
}

const query = reactive({
  pageNum: 1,
  pageSize: 10,
  userName: '',
  phoneNumber: '',
  status: undefined as number | undefined,
  deptId: undefined as number | undefined,
  /** ADR-010：员工与零售客户同表，按类型区分 */
  userType: undefined as string | undefined,
})

/** 用户类型展示（customer 是零售域邀请进来的客户/店员） */
const USER_TYPES: Record<string, { label: string; cls: string }> = {
  employee: { label: '员工', cls: 'bg-[var(--color-primary)]/10 text-[var(--color-primary)]' },
  customer: { label: '客户', cls: 'bg-[var(--color-warning,#f59e0b)]/15 text-[var(--color-warning,#b45309)]' },
  partner: { label: '伙伴', cls: 'bg-muted text-muted-foreground' },
}
const typeOf = (t?: string) => USER_TYPES[t ?? ''] ?? { label: t || '-', cls: 'bg-muted text-muted-foreground' }

const formData = reactive<UserForm>({
  userName: '', nickName: '', email: '', phoneNumber: '',
  sex: '1', password: '', deptIds: [], postIds: [], roleIds: [], status: 1, remark: '',
  userType: 'employee',
})

const pwdForm = reactive({ userId: 0, userName: '', password: '' })

async function loadUsers() {
  loading.value = true
  try {
    const data = await get<PagedResult<UserResponse>>('/system/user/list', { ...query })
    users.value = data.rows
    total.value = data.total
  } finally { loading.value = false }
}

async function loadDepts() {
  const data = await get<DeptResponse[]>('/system/dept/tree')
  deptTree.value = data
}

async function loadRoles() {
  const data = await get<PagedResult<RoleResponse>>('/system/role/list', { pageNum: 1, pageSize: 100 })
  roles.value = data.rows
}

async function loadPosts() {
  const data = await get<PagedResult<PostResponse>>('/system/post/list', { pageNum: 1, pageSize: 100 })
  posts.value = data.rows
}

function resetQuery() {
  query.userName = ''
  query.phoneNumber = ''
  query.status = undefined
  query.deptId = undefined
  query.userType = undefined
  loadUsers()
}

function handleDeptClick(node: DeptResponse) {
  query.deptId = node.deptId
  loadUsers()
}

function toggleSelect(userId: number) {
  const idx = selectedIds.value.indexOf(userId)
  if (idx >= 0) selectedIds.value.splice(idx, 1)
  else selectedIds.value.push(userId)
}

function toggleSelectAll() {
  if (selectedIds.value.length === filteredRows.value.length) {
    selectedIds.value = []
  } else {
    selectedIds.value = filteredRows.value.map(u => u.userId)
  }
}

function openAdd() {
  isEdit.value = false
  Object.assign(formData, { userName: '', nickName: '', email: '', phoneNumber: '', sex: '1', password: '', deptIds: [], postIds: [], roleIds: [], status: 1, remark: '', userType: 'employee' })
  delete formData.userId
  submitError.value = ''
  dialogOpen.value = true
}

function openEdit(row: UserResponse) {
  isEdit.value = true
  Object.assign(formData, {
    userId: row.userId,
    userName: row.userName,
    nickName: row.nickName,
    email: row.email,
    phoneNumber: row.phoneNumber ?? '',
    sex: row.sex,
    deptIds: row.deptIds ?? (row.deptId ? [row.deptId] : []),
    postIds: row.postIds ?? (row.postId ? [row.postId] : []),
    roleIds: [],
    status: row.status,
    remark: row.remark ?? '',
    userType: row.userType || 'employee',
  })
  submitError.value = ''
  dialogOpen.value = true
}

async function handleSubmit() {
  if (!formData.userName) { submitError.value = '请输入用户名'; return }
  if (!formData.nickName) { submitError.value = '请输入昵称'; return }
  if (!formData.email) { submitError.value = '请输入邮箱'; return }
  if (!isEdit.value && !formData.password) { submitError.value = '请输入密码'; return }
  submitError.value = ''
  submitting.value = true
  try {
    if (isEdit.value) {
      await put('/system/user', formData)
    } else {
      await post('/system/user', formData)
    }
    dialogOpen.value = false
    loadUsers()
  } catch {
    submitError.value = '操作失败，请重试'
  } finally { submitting.value = false }
}

async function handleDelete(row: UserResponse) {
  if (!confirm(`确认删除用户 "${row.userName}" 吗？`)) return
  await del(`/system/user/${row.userId}`)
  loadUsers()
}

async function handleBatchDelete() {
  if (!selectedIds.value.length) return
  if (!confirm(`确认删除选中的 ${selectedIds.value.length} 个用户吗？`)) return
  await del(`/system/user/${selectedIds.value.join(',')}`)
  selectedIds.value = []
  loadUsers()
}

async function handleStatusChange(row: UserResponse) {
  await put('/system/user/status', { userId: row.userId, status: row.status })
}

function openResetPwd(row: UserResponse) {
  pwdForm.userId = row.userId
  pwdForm.userName = row.userName
  pwdForm.password = ''
  pwdError.value = ''
  resetPwdOpen.value = true
}

async function handleResetPwd() {
  pwdError.value = ''
  if (!pwdForm.password) { pwdError.value = '请输入新密码'; return }
  if (pwdForm.password.length < 8) { pwdError.value = '密码至少 8 位'; return }
  try {
    await put('/system/user/resetPwd', { userId: pwdForm.userId, newPassword: pwdForm.password })
    resetPwdOpen.value = false
  } catch (e) {
    pwdError.value = (e as Error).message || '重置密码失败'
  }
}

function handleExport() {
  const params = new URLSearchParams()
  if (query.userName) params.set('userName', query.userName)
  if (query.phoneNumber) params.set('phoneNumber', query.phoneNumber)
  if (query.status !== undefined) params.set('status', String(query.status))
  if (query.deptId !== undefined) params.set('deptId', String(query.deptId))
  if (query.userType) params.set('userType', query.userType)
  const BASE = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5001'
  window.open(`${BASE}/api/system/user/export?${params.toString()}`, '_blank')
}

function handleDownloadTemplate() {
  const BASE = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5001'
  window.open(`${BASE}/api/system/user/importTemplate`, '_blank')
}

const importFile = ref<File | null>(null)
const importLoading = ref(false)
const importDialogOpen = ref(false)
const importResult = ref('')

async function handleImport() {
  if (!importFile.value) return
  importLoading.value = true
  importResult.value = ''
  try {
    const form = new FormData()
    form.append('file', importFile.value)
    const result = await post<{ successCount: number; failCount: number; failMessages: string[] }>(
      '/system/user/import', form
    )
    importResult.value = `成功 ${result.successCount} 条，失败 ${result.failCount} 条`
    if (result.failMessages?.length) {
      importResult.value += '\n' + result.failMessages.join('\n')
    }
    loadUsers()
  } catch {
    importResult.value = '导入失败，请检查文件格式'
  } finally {
    importLoading.value = false
    importFile.value = null
  }
}

// Flatten dept tree for rendering
function flattenDepts(nodes: DeptResponse[], depth = 0): Array<DeptResponse & { depth: number }> {
  const result: Array<DeptResponse & { depth: number }> = []
  for (const n of nodes) {
    result.push({ ...n, depth })
    if (n.children?.length) result.push(...flattenDepts(n.children, depth + 1))
  }
  return result
}

onMounted(() => {
  loadUsers()
  loadDepts()
  loadRoles()
  loadPosts()
})
</script>

<template>
  <div class="flex gap-3 h-[calc(100vh-160px)]">
    <!-- Dept tree sidebar -->
    <div class="w-[200px] shrink-0 bg-card border border-border rounded-lg overflow-hidden flex flex-col">
      <div class="px-3 py-2.5 border-b border-border">
        <span class="text-[12px] font-semibold text-foreground">组织机构</span>
      </div>
      <div class="flex-1 overflow-y-auto py-1">
        <button
          v-for="node in flattenDepts(deptTree)"
          :key="node.deptId"
          :class="[
            'w-full flex items-center h-[var(--row-h)] px-2 text-[12px] rounded transition-colors cursor-pointer border-0 text-left',
            query.deptId === node.deptId
              ? 'bg-primary-soft text-primary-soft-fg font-medium'
              : 'text-muted-foreground hover:bg-muted hover:text-foreground'
          ]"
          :style="{ paddingLeft: `${8 + node.depth * 12}px` }"
          @click="handleDeptClick(node)"
        >
          {{ node.deptName }}
        </button>
      </div>
    </div>

    <!-- Main content -->
    <div class="flex-1 min-w-0 flex flex-col bg-card border border-border rounded-lg overflow-hidden">
      <!-- Custom filter bar -->
      <div class="px-4 py-2 border-b border-border">
        <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
      </div>

      <!-- Search bar -->
      <div class="flex items-center gap-2 px-4 py-3 border-b border-border flex-wrap">
        <div class="flex items-center gap-1.5">
          <span class="text-[12px] text-muted-foreground">用户名</span>
          <input
            v-model="query.userName"
            placeholder="用户名"
            class="h-7 w-[120px] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring"
          />
        </div>
        <div class="flex items-center gap-1.5">
          <span class="text-[12px] text-muted-foreground">手机号</span>
          <input
            v-model="query.phoneNumber"
            placeholder="手机号"
            class="h-7 w-[120px] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring"
          />
        </div>
        <div class="flex items-center gap-1.5">
          <span class="text-[12px] text-muted-foreground">类型</span>
          <select
            v-model="query.userType"
            class="h-7 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring"
          >
            <option :value="undefined">全部</option>
            <option value="employee">员工</option>
            <option value="customer">客户</option>
            <option value="partner">伙伴</option>
          </select>
        </div>
        <div class="flex items-center gap-1.5">
          <span class="text-[12px] text-muted-foreground">状态</span>
          <select
            v-model="query.status"
            class="h-7 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring"
          >
            <option :value="undefined">全部</option>
            <option :value="1">正常</option>
            <option :value="0">停用</option>
          </select>
        </div>
        <button
          class="h-7 px-3 bg-primary text-primary-foreground text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:opacity-90 cursor-pointer border-0"
          @click="loadUsers"
        >
          <Search :size="12" /> 搜索
        </button>
        <button
          class="h-7 px-3 bg-muted text-foreground text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:bg-muted/80 cursor-pointer border border-border"
          @click="resetQuery"
        >
          <RefreshCw :size="12" /> 重置
        </button>
      </div>

      <!-- Action bar -->
      <div class="flex items-center gap-2 px-4 py-2.5 border-b border-border">
        <button
          v-if="userStore.hasPermission('system:user:add')"
          class="h-7 px-3 bg-primary text-primary-foreground text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:opacity-90 cursor-pointer border-0"
          @click="openAdd"
        >
          <Plus :size="12" /> 新增
        </button>
        <button
          v-if="userStore.hasPermission('system:user:delete')"
          :disabled="!selectedIds.length"
          class="h-7 px-3 bg-danger/10 text-danger text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:bg-danger/20 cursor-pointer border border-danger/20 disabled:opacity-40"
          @click="handleBatchDelete"
        >
          <Trash2 :size="12" /> 删除
        </button>
        <button
          v-if="userStore.hasPermission('system:user:export')"
          class="h-7 px-3 bg-muted text-foreground text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:bg-muted/80 cursor-pointer border border-border"
          @click="handleExport"
        >
          <Download :size="12" /> 导出
        </button>
        <button
          v-if="userStore.hasPermission('system:user:import')"
          class="h-7 px-3 bg-muted text-foreground text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:bg-muted/80 cursor-pointer border border-border"
          @click="importDialogOpen = true"
        >
          <Upload :size="12" /> 导入
        </button>
      </div>

      <!-- Table -->
      <div class="flex-1 overflow-auto">
        <table class="w-full">
          <thead class="sticky top-0 z-10">
            <tr class="bg-subtle border-b border-border">
              <th class="w-10 px-3 py-2.5 text-center">
                <input
                  type="checkbox"
                  :checked="selectedIds.length === filteredRows.length && filteredRows.length > 0"
                  class="w-3.5 h-3.5 rounded border-border cursor-pointer"
                  @change="toggleSelectAll"
                />
              </th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">用户名</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">昵称</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">类型</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">部门</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">手机号</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">邮箱</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">状态</th>
              <th class="text-left text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">创建时间</th>
              <th class="text-right text-[11px] uppercase tracking-wide text-muted-foreground px-3 py-2.5 font-medium">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="loading">
              <td colspan="10" class="py-8 text-center text-[12px] text-muted-foreground">加载中...</td>
            </tr>
            <tr v-else-if="!filteredRows.length">
              <td colspan="10" class="py-8 text-center text-[12px] text-muted-foreground">暂无数据</td>
            </tr>
            <tr
              v-else
              v-for="row in filteredRows"
              :key="row.userId"
              class="border-b border-border last:border-0 hover:bg-subtle"
            >
              <td class="px-3 py-2 text-center">
                <input
                  type="checkbox"
                  :checked="selectedIds.includes(row.userId)"
                  class="w-3.5 h-3.5 rounded border-border cursor-pointer"
                  @change="toggleSelect(row.userId)"
                />
              </td>
              <td class="px-3 py-2 text-[12px] text-foreground font-medium">{{ row.userName }}</td>
              <td class="px-3 py-2 text-[12px] text-foreground">{{ row.nickName }}</td>
              <td class="px-3 py-2">
                <span class="px-1.5 py-0.5 rounded text-[11px]" :class="typeOf(row.userType).cls">
                  {{ typeOf(row.userType).label }}
                </span>
                <span v-if="row.source && row.source !== 'umc'" class="ml-1 text-[10px] text-muted-foreground">
                  {{ row.source }}
                </span>
              </td>
              <td class="px-3 py-2 text-[12px] text-muted-foreground">{{ row.deptName }}</td>
              <td class="px-3 py-2 text-[12px] font-mono-tnum text-foreground">{{ row.phoneNumber || '-' }}</td>
              <td class="px-3 py-2 text-[12px] text-muted-foreground max-w-[160px] truncate">{{ row.email }}</td>
              <td class="px-3 py-2">
                <input
                  type="checkbox"
                  :checked="row.status === 1"
                  class="w-8 h-4 cursor-pointer appearance-none rounded-full transition-colors"
                  :style="{
                    backgroundColor: row.status === 1 ? 'var(--color-primary)' : 'var(--color-muted-foreground)',
                  }"
                  @change="() => { row.status = row.status === 1 ? 0 : 1; handleStatusChange(row) }"
                />
              </td>
              <td class="px-3 py-2 text-[12px] text-muted-foreground">{{ row.createTime.slice(0, 10) }}</td>
              <td class="px-3 py-2 text-right">
                <div class="flex items-center justify-end gap-1">
                  <button
                    v-if="userStore.hasPermission('system:user:edit')"
                    class="h-6 px-2 text-[11px] text-primary hover:bg-primary-soft rounded cursor-pointer border-0 bg-transparent flex items-center gap-1"
                    @click="openEdit(row)"
                  >
                    <Edit :size="11" /> 编辑
                  </button>
                  <button
                    v-if="userStore.hasPermission('system:user:delete')"
                    class="h-6 px-2 text-[11px] text-danger hover:bg-danger/10 rounded cursor-pointer border-0 bg-transparent flex items-center gap-1"
                    @click="handleDelete(row)"
                  >
                    <Trash2 :size="11" /> 删除
                  </button>
                  <button
                    v-if="userStore.hasPermission('system:user:resetPwd')"
                    class="h-6 px-2 text-[11px] text-warning hover:bg-warning/10 rounded cursor-pointer border-0 bg-transparent flex items-center gap-1"
                    @click="openResetPwd(row)"
                  >
                    <KeyRound :size="11" /> 重置密码
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- Pagination -->
      <div class="flex items-center justify-between px-4 py-2.5 border-t border-border bg-card">
        <span class="text-[12px] text-muted-foreground">
          共 {{ filter.activeRules.value.length ? filteredRows.length : total }} 条
        </span>
        <div class="flex items-center gap-1">
          <button
            :disabled="query.pageNum <= 1"
            class="h-7 px-2 text-[12px] text-foreground bg-muted rounded border border-border disabled:opacity-40 cursor-pointer hover:bg-muted/80"
            @click="() => { query.pageNum--; loadUsers() }"
          >
            上一页
          </button>
          <span class="h-7 px-3 flex items-center text-[12px] text-foreground">{{ query.pageNum }}</span>
          <button
            :disabled="query.pageNum * query.pageSize >= total"
            class="h-7 px-2 text-[12px] text-foreground bg-muted rounded border border-border disabled:opacity-40 cursor-pointer hover:bg-muted/80"
            @click="() => { query.pageNum++; loadUsers() }"
          >
            下一页
          </button>
        </div>
      </div>
    </div>
  </div>

  <!-- User form dialog -->
  <Dialog v-model:open="dialogOpen">
    <DialogContent class="w-[600px]">
      <DialogHeader>
        <DialogTitle>{{ isEdit ? '编辑用户' : '新增用户' }}</DialogTitle>
      </DialogHeader>
      <div class="grid grid-cols-2 gap-4 py-2">
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">用户名 <span class="text-danger">*</span></label>
          <input v-model="formData.userName" :disabled="isEdit" placeholder="登录用户名" class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring disabled:bg-muted disabled:text-muted-foreground" />
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">昵称 <span class="text-danger">*</span></label>
          <input v-model="formData.nickName" placeholder="用户昵称" class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring" />
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">邮箱 <span class="text-danger">*</span></label>
          <input v-model="formData.email" placeholder="邮箱地址" class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring" />
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">手机号</label>
          <input v-model="formData.phoneNumber" placeholder="手机号码" class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring" />
        </div>
        <div v-if="!isEdit">
          <label class="block text-[12px] font-medium text-foreground mb-1">密码 <span class="text-danger">*</span></label>
          <input v-model="formData.password" type="password" placeholder="登录密码" class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring" />
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">性别</label>
          <select v-model="formData.sex" class="w-full h-8 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring">
            <option value="1">男</option>
            <option value="0">女</option>
            <option value="2">未知</option>
          </select>
        </div>
        <div v-if="isEdit">
          <label class="block text-[12px] font-medium text-foreground mb-1">用户类型</label>
          <select v-model="formData.userType" class="w-full h-8 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring">
            <option value="employee">员工</option>
            <option value="customer">客户</option>
            <option value="partner">伙伴（店面会员）</option>
          </select>
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">职位</label>
          <select v-model="formData.postIds[0]" class="w-full h-8 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring">
            <option :value="undefined">请选择职位</option>
            <option v-for="p in posts" :key="p.postId" :value="p.postId">{{ p.postName }}</option>
          </select>
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">角色</label>
          <select v-model="formData.roleIds[0]" class="w-full h-8 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring">
            <option :value="undefined">请选择角色</option>
            <option v-for="r in roles" :key="r.roleId" :value="r.roleId">{{ r.roleName }}</option>
          </select>
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">状态</label>
          <div class="flex gap-4">
            <label v-for="opt in [{ v: 1, l: '正常' }, { v: 0, l: '停用' }]" :key="opt.v" class="flex items-center gap-1.5 cursor-pointer">
              <input v-model="formData.status" type="radio" :value="opt.v" class="w-3.5 h-3.5" />
              <span class="text-[12px] text-foreground">{{ opt.l }}</span>
            </label>
          </div>
        </div>
        <div class="col-span-2">
          <label class="block text-[12px] font-medium text-foreground mb-1">备注</label>
          <textarea v-model="formData.remark" rows="2" class="w-full px-2.5 py-1.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring resize-none" />
        </div>
      </div>
      <p v-if="submitError" class="text-[12px] text-danger mt-1">{{ submitError }}</p>
      <DialogFooter>
        <button class="h-8 px-4 bg-muted text-foreground text-[12px] rounded-[var(--radius)] hover:bg-muted/80 cursor-pointer border border-border" @click="dialogOpen = false">取消</button>
        <button :disabled="submitting" class="h-8 px-4 bg-primary text-primary-foreground text-[12px] rounded-[var(--radius)] hover:opacity-90 disabled:opacity-50 cursor-pointer border-0" @click="handleSubmit">确定</button>
      </DialogFooter>
    </DialogContent>
  </Dialog>

  <!-- Reset password dialog -->
  <Dialog v-model:open="resetPwdOpen">
    <DialogContent class="w-[400px]">
      <DialogHeader>
        <DialogTitle>重置密码</DialogTitle>
      </DialogHeader>
      <div class="space-y-3 py-2">
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">用户名</label>
          <input :value="pwdForm.userName" disabled class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-muted text-[12px] text-muted-foreground" />
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">新密码</label>
          <input v-model="pwdForm.password" type="password" placeholder="请输入新密码（至少8位）" class="w-full h-8 px-2.5 rounded-[var(--radius)] border border-input bg-background text-[12px] focus:outline-none focus:ring-1 focus:ring-ring" />
        </div>
        <p v-if="pwdError" class="text-[12px] text-danger">{{ pwdError }}</p>
      </div>
      <DialogFooter>
        <button class="h-8 px-4 bg-muted text-foreground text-[12px] rounded-[var(--radius)] hover:bg-muted/80 cursor-pointer border border-border" @click="resetPwdOpen = false">取消</button>
        <button class="h-8 px-4 bg-primary text-primary-foreground text-[12px] rounded-[var(--radius)] hover:opacity-90 cursor-pointer border-0" @click="handleResetPwd">确定</button>
      </DialogFooter>
    </DialogContent>
  </Dialog>

  <!-- Import dialog -->
  <Dialog v-model:open="importDialogOpen">
    <DialogContent class="w-[460px]">
      <DialogHeader>
        <DialogTitle>批量导入用户</DialogTitle>
      </DialogHeader>
      <div class="space-y-4 py-2">
        <div class="flex items-center gap-2">
          <span class="text-[12px] text-muted-foreground">先下载模板，填写后上传：</span>
          <button
            class="h-7 px-3 bg-muted text-foreground text-[12px] rounded-[var(--radius)] flex items-center gap-1.5 hover:bg-muted/80 cursor-pointer border border-border"
            @click="handleDownloadTemplate"
          >
            <Download :size="12" /> 下载模板
          </button>
        </div>
        <div>
          <label class="block text-[12px] font-medium text-foreground mb-1">选择 Excel 文件</label>
          <input
            type="file"
            accept=".xlsx,.xls"
            class="block w-full text-[12px] text-muted-foreground file:mr-3 file:h-7 file:px-3 file:rounded-[var(--radius)] file:border file:border-border file:bg-muted file:text-foreground file:text-[12px] file:cursor-pointer"
            @change="e => { const f = (e.target as HTMLInputElement).files?.[0]; importFile = f ?? null }"
          />
        </div>
        <pre v-if="importResult" class="text-[12px] text-foreground bg-subtle rounded-[var(--radius)] p-3 whitespace-pre-wrap max-h-[140px] overflow-y-auto">{{ importResult }}</pre>
      </div>
      <DialogFooter>
        <button class="h-8 px-4 bg-muted text-foreground text-[12px] rounded-[var(--radius)] hover:bg-muted/80 cursor-pointer border border-border" @click="importDialogOpen = false; importResult = ''">关闭</button>
        <button
          :disabled="!importFile || importLoading"
          class="h-8 px-4 bg-primary text-primary-foreground text-[12px] rounded-[var(--radius)] hover:opacity-90 disabled:opacity-50 cursor-pointer border-0"
          @click="handleImport"
        >{{ importLoading ? '导入中...' : '开始导入' }}</button>
      </DialogFooter>
    </DialogContent>
  </Dialog>
</template>
