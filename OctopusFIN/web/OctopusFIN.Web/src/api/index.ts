import type { ApiResponse, PagedResult } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

// ── 凭证 ──────────────────────────────────────────────────────
export interface VoucherEntry {
  entryId: number
  accountId: number
  accountCode: string
  accountName: string
  summary: string
  debitAmount: number
  creditAmount: number
}

export interface Voucher {
  voucherId: number
  voucherNo: string
  periodId: number
  voucherDate: string
  voucherType: string
  summary: string
  totalDebit: number
  totalCredit: number
  status: string
  source: string
  postedAt: string | null
  entries?: VoucherEntry[]
}

export interface VoucherEntryInput {
  accountId: number
  summary?: string
  debitAmount: number
  creditAmount: number
  currency?: string
}

export async function getVouchers(params: { periodId?: number; status?: string; source?: string; rules?: string; pageNum: number; pageSize: number }): Promise<PagedResult<Voucher>> {
  return unwrap(await http.get<ApiResponse<PagedResult<Voucher>>>('/voucher', { params }))
}

export async function getVoucher(id: number): Promise<Voucher> {
  return unwrap(await http.get<ApiResponse<Voucher>>(`/voucher/${id}`))
}

export interface RelatedLink {
  system: string
  type: string
  id: string | null
  label: string
  url: string | null
}

export interface VoucherSource {
  voucherId: number
  voucherNo: string
  source: string
  sourceRef: string | null
  sourceSystem: string | null
  sourceType: string | null
  hasSource: boolean
  links: RelatedLink[]
}

export async function getVoucherSource(id: number): Promise<VoucherSource> {
  return unwrap(await http.get<ApiResponse<VoucherSource>>(`/voucher/${id}/source`))
}

export async function createVoucher(data: {
  periodId?: number
  voucherDate?: string
  voucherType?: string
  summary?: string
  source?: string
  sourceRef?: string
  entries: VoucherEntryInput[]
}): Promise<Voucher> {
  return unwrap(await http.post<ApiResponse<Voucher>>('/voucher', data))
}

export async function postVoucher(id: number): Promise<Voucher> {
  return unwrap(await http.put<ApiResponse<Voucher>>(`/voucher/${id}/post`))
}

export async function voidVoucher(id: number): Promise<Voucher> {
  return unwrap(await http.put<ApiResponse<Voucher>>(`/voucher/${id}/void`))
}

// ── 科目 ──────────────────────────────────────────────────────
export interface Account {
  accountId: number
  accountCode: string
  accountName: string
  accountType: string
  direction: string
  parentId: number | null
  level: number
  isLeaf: boolean
  status: string
  remark: string | null
}

export async function getAccounts(params?: { type?: string; keyword?: string }): Promise<Account[]> {
  return unwrap(await http.get<ApiResponse<Account[]>>('/account', { params }))
}

export async function createAccount(data: Partial<Account> & { accountCode: string; accountName: string }): Promise<Account> {
  return unwrap(await http.post<ApiResponse<Account>>('/account', data))
}

export async function updateAccount(id: number, data: { accountName?: string; remark?: string; status?: string }): Promise<Account> {
  return unwrap(await http.put<ApiResponse<Account>>(`/account/${id}`, data))
}

// ── 会计期间 ──────────────────────────────────────────────────
export interface Period {
  periodId: number
  periodCode: string
  year: number
  month: number
  status: string
  closedAt: string | null
}

export async function getPeriods(): Promise<Period[]> {
  return unwrap(await http.get<ApiResponse<Period[]>>('/period'))
}

export async function getCurrentPeriod(): Promise<Period> {
  return unwrap(await http.get<ApiResponse<Period>>('/period/current'))
}

export async function closePeriod(id: number): Promise<Period> {
  return unwrap(await http.put<ApiResponse<Period>>(`/period/${id}/close`))
}

export async function reopenPeriod(id: number): Promise<Period> {
  return unwrap(await http.put<ApiResponse<Period>>(`/period/${id}/reopen`))
}

// ── 应收应付 ──────────────────────────────────────────────────
export interface ArInvoice {
  invoiceId: number
  invoiceNo: string
  customerName: string
  amount: number
  receivedAmount: number
  currency: string
  invoiceDate: string
  dueDate: string | null
  status: string
}

export interface ApInvoice {
  invoiceId: number
  invoiceNo: string
  supplierName: string
  amount: number
  paidAmount: number
  currency: string
  invoiceDate: string
  dueDate: string | null
  status: string
}

export async function getArList(status?: string): Promise<ArInvoice[]> {
  return unwrap(await http.get<ApiResponse<ArInvoice[]>>('/ar', { params: { status } }))
}

export async function registerReceipt(id: number, data: { amount: number; paymentMethod?: string; bankReference?: string }): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/ar/${id}/receipt`, data))
}

export async function getApList(status?: string): Promise<ApInvoice[]> {
  return unwrap(await http.get<ApiResponse<ApInvoice[]>>('/ap', { params: { status } }))
}

export async function registerPayment(id: number, data: { amount: number; paymentMethod?: string; bankReference?: string }): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/ap/${id}/payment`, data))
}

// ── 应收应付账龄 ────────────────────────────────────────────
export interface AgingBucketRow {
  label: string
  amount: number
  count: number
}
export interface AgingDetailRow {
  invoiceId: number
  invoiceNo: string
  counterparty: string
  invoiceDate: string
  dueDate: string | null
  outstanding: number
  agingDays: number
  bucket: string
  isOverdue: boolean
}
export interface AgingReport {
  asOf: string
  totalOutstanding: number
  invoiceCount: number
  overdueAmount: number
  overdueCount: number
  buckets: AgingBucketRow[]
  items: AgingDetailRow[]
}
export interface PaymentPlanBucketRow {
  label: string
  amount: number
  count: number
}
export interface PaymentPlanReport {
  asOf: string
  totalPlanned: number
  buckets: PaymentPlanBucketRow[]
}

export async function getArAging(asOf?: string): Promise<AgingReport> {
  return unwrap(await http.get<ApiResponse<AgingReport>>('/ar/aging', { params: { asOf } }))
}
export async function getApAging(asOf?: string): Promise<AgingReport> {
  return unwrap(await http.get<ApiResponse<AgingReport>>('/ap/aging', { params: { asOf } }))
}
export async function getApPaymentPlan(asOf?: string): Promise<PaymentPlanReport> {
  return unwrap(await http.get<ApiResponse<PaymentPlanReport>>('/ap/payment-plan', { params: { asOf } }))
}

// ── 报表 ──────────────────────────────────────────────────────
export interface TrialBalanceRow {
  accountCode: string
  accountName: string
  direction: string
  debitTotal: number
  creditTotal: number
  balance: number
}

export interface TrialBalanceResponse {
  rows: TrialBalanceRow[]
  totalDebit: number
  totalCredit: number
  isBalanced: boolean
}

export interface MonthEndClosingReport {
  periodId: number
  periodCode: string
  periodStatus: string
  closedAt: string | null
  closedBy: number | null
  voucherTotal: number
  postedCount: number
  draftCount: number
  voidCount: number
  postedDebit: number
  postedCredit: number
  revenueTotal: number
  expenseTotal: number
  netProfit: number
  closingVoucherNo: string | null
  closingAmount: number | null
  balanceSnapshot: TrialBalanceRow[]
  trialBalanceOk: boolean
}

export async function getTrialBalance(periodId?: number): Promise<TrialBalanceResponse> {
  return unwrap(await http.get<ApiResponse<TrialBalanceResponse>>('/reports/trial-balance', { params: { periodId } }))
}

export async function getMonthEndClosing(periodId: number): Promise<MonthEndClosingReport> {
  return unwrap(await http.get<ApiResponse<MonthEndClosingReport>>(`/reports/month-end-closing/${periodId}`))
}

// ── 访问控制（FIN 本地 RBAC 事实源）──────────────────────────
/**
 * GET /api/fin/my-perms — 当前用户权限清单。
 *
 * 菜单与按钮门禁都以它为准，与后端 [RequirePermission] 同一套码，
 * 避免「前端藏了、后端没拦」或反过来。管理员拿到通配 `*`。
 */
export async function getMyPerms(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/fin/my-perms'))
}

/** UMC 下发的菜单节点（扁平，前端按 parentId 构树） */
export interface MenuNode {
  menuId: number
  parentId: number
  menuName: string
  menuType: 'M' | 'C' | 'F'
  path: string
  orderNum: number
}

export interface MyMenus {
  /** umc=来自 UMC 配置；local=UMC 不可达时的本地兜底 */
  source: 'umc' | 'local' | 'anonymous'
  menus: MenuNode[]
}

/** GET /api/fin/my-menus — 侧边栏菜单事实源，失败时返回本地清单 */
export async function getMyMenus(): Promise<MyMenus> {
  return unwrap(await http.get<ApiResponse<MyMenus>>('/fin/my-menus'))
}

// ── 角色化 BI（docs/plans/FIN_SYSTEM_PLAN.md 第 3 节）──────────────────────

export interface DimRankRow {
  dimensionId: number | null
  label: string
  revenue: number
  cogs: number
  grossProfit: number
  grossMargin: number
}

export interface TrendRow {
  periodCode: string
  revenue: number
  cogs: number
  grossProfit: number
  grossMargin: number
}

export interface CeoDashboard {
  revenue: number
  cogs: number
  grossProfit: number
  grossMargin: number
  netProfit: number
  cash: number
  arOpen: number
  apOpen: number
  arOverdueCount: number
  byChannel: DimRankRow[]
  byProduct: DimRankRow[]
  byCustomer: DimRankRow[]
  bySalesRep: DimRankRow[]
  trend: TrendRow[]
}

export interface SalesCustomerRow {
  customerId: number
  customerName: string
  orderAmount: number
}

export interface SalesDashboard {
  salesRepId: number
  salesRepName: string
  orderAmount: number
  cogs: number
  commissionBase: number
  received: number
  unreceived: number
  collectionRate: number
  customerCount: number
  arInvoiceCount: number
  customers: SalesCustomerRow[]
  byProduct: DimRankRow[]
}

export interface SourceRow {
  source: string
  count: number
  amount: number
}

export interface AccountantDashboard {
  draftVoucherCount: number
  draftVoucherAmount: number
  currentPeriodCode: string
  currentPeriodStatus: string
  trialDebit: number
  trialCredit: number
  isBalanced: boolean
  arOpen: number
  arOpenCount: number
  apOpen: number
  apOpenCount: number
  unmatchedBankCount: number
  alerts: string[]
  bySource: SourceRow[]
}

/** 当前用户的 FIN 角色（ceo / sales / accountant，空串表示无） */
export async function getBiRole(): Promise<string> {
  return unwrap(await http.get<ApiResponse<string>>('/bi/role'))
}

export async function getCeoDashboard(params?: { periodId?: number; organizationId?: number }): Promise<CeoDashboard> {
  return unwrap(await http.get<ApiResponse<CeoDashboard>>('/bi/ceo', { params }))
}

/** 业务员看板：服务端强制按当前登录用户过滤，不接受传 salesRepId */
export async function getSalesDashboard(params?: { periodId?: number }): Promise<SalesDashboard> {
  return unwrap(await http.get<ApiResponse<SalesDashboard>>('/bi/sales', { params }))
}

export async function getAccountantDashboard(params?: { periodId?: number }): Promise<AccountantDashboard> {
  return unwrap(await http.get<ApiResponse<AccountantDashboard>>('/bi/accountant', { params }))
}

// ── 成本核算（docs/plans/FIN_SYSTEM_PLAN.md 第 5 节）──────────────────────

export interface CostObject {
  objectId: number
  objectCode: string
  objectName: string
  objectType: string
  status: string
}

export interface ProductCost {
  costId: number
  objectId: number
  objectCode: string
  objectName: string
  version: string
  materialCost: number
  laborCost: number
  overheadCost: number
  totalCost: number
  price: number
  grossMargin: number
}

export interface CostComponent {
  componentId: number
  costElement: string
  refCode: string
  refName: string
  quantity: number
  unitPrice: number
  amount: number
}

export async function getCostObjects(): Promise<CostObject[]> {
  return unwrap(await http.get<ApiResponse<CostObject[]>>('/cost/objects'))
}

export async function getProductCosts(): Promise<ProductCost[]> {
  return unwrap(await http.get<ApiResponse<ProductCost[]>>('/cost/products'))
}

export async function getCostComponents(costId: number): Promise<CostComponent[]> {
  return unwrap(await http.get<ApiResponse<CostComponent[]>>(`/cost/products/${costId}/components`))
}

export async function recalculateCosts(): Promise<{ updated: number }> {
  return unwrap(await http.post<ApiResponse<{ updated: number }>>('/cost/recalculate'))
}

export interface MeProfile {
  userId: number
  userName: string
  nickName?: string | null
  email?: string | null
  tenantId?: number | null
  tenant?: string | null
  dept?: string | null
  scopeLabel?: string | null
  finRoles: string[]
}

/** GET /api/me — UMC 身份上下文中的租户/部门/数据范围（只读，不伪造） */
export async function getMe(): Promise<MeProfile> {
  const meHttp = createAuthedHttp('/api/me')
  return unwrap(await meHttp.get<ApiResponse<MeProfile>>(''))
}
