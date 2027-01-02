import type { ApiResponse, PagedResult } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

// ── 渠道与店铺 ────────────────────────────────────────────────
export interface Channel {
  channelId: number
  channelCode: string
  channelName: string
  channelType: string
  status: string
  remark: string | null
  createdAt: string
}

export interface Shop {
  shopId: number
  channelId: number
  shopCode: string
  shopName: string
  region: string | null
  currency: string
  status: string
  createdAt: string
  channel?: Channel | null
}

export interface AdapterInfo {
  channelCode: string
  mode: 'live' | 'simulated' | 'sandbox'
  description: string
}

export interface SkuMapping {
  mappingId: number
  channelId: number
  channelSkuCode: string
  plmProductId: number
  note: string | null
  createdAt: string
}

export async function getChannels(): Promise<Channel[]> {
  return unwrap(await http.get<ApiResponse<Channel[]>>('/catalog/channels'))
}

export async function getShops(channelId?: number): Promise<Shop[]> {
  return unwrap(await http.get<ApiResponse<Shop[]>>('/catalog/shops', { params: { channelId } }))
}

export async function getAdapters(): Promise<AdapterInfo[]> {
  return unwrap(await http.get<ApiResponse<AdapterInfo[]>>('/channel-sync/adapters'))
}

export async function getMappings(channelId?: number): Promise<SkuMapping[]> {
  return unwrap(await http.get<ApiResponse<SkuMapping[]>>('/catalog/sku-mappings', { params: { channelId } }))
}

export async function createMapping(data: { channelId: number; channelSkuCode: string; plmProductId: number; note?: string }): Promise<SkuMapping> {
  return unwrap(await http.post<ApiResponse<SkuMapping>>('/catalog/sku-mappings', data))
}

export interface SyncOutcome {
  fetched: number
  created: number
  skipped: number
}

export async function syncOrders(shopId: number, since?: string): Promise<SyncOutcome> {
  return unwrap(await http.post<ApiResponse<SyncOutcome>>(`/channel-sync/sync/${shopId}`, null, { params: { since } }))
}

export async function pushShipment(orderId: number, trackingNo: string, carrier: string): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/channel-sync/shipment/${orderId}`, { trackingNo, carrier }))
}

export async function pushStock(shopId: number, items: { channelSkuCode: string; quantity: number }[]): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/channel-sync/stock/${shopId}`, { items }))
}

// ── 订单 ──────────────────────────────────────────────────────
export interface OrderItem {
  itemId: number
  channelSkuCode: string
  plmProductId: number | null
  productName: string
  spec: string | null
  quantity: number
  unitPrice: number
  amount: number
  isGift: boolean
  sourceRuleId: number | null
}

export interface Order {
  orderId: number
  orderNo: string
  shopId: number
  externalOrderNo: string
  customerName: string
  totalAmount: number
  paidAmount: number
  currency: string
  status: string
  orderType: string
  parentOrderId?: number | null
  wmsOutboundOrderId?: number | null
  splitGroup: string | null
  warehouseCode: string | null
  allocationRuleId: number | null
  orderDate: string
  shippedAt: string | null
  completedAt?: string | null
  /** 履约截止时间：默认下单 + 48h，可人工调整，用于「最近/最晚到期」组合排序 */
  fulfillmentDueAt?: string | null
  remark: string | null
  shop?: Shop | null
  items?: OrderItem[]
  /** V2 P1：由 OMS 后端聚合 UMC 用户主数据，UMC 不可达时为 null */
  createdByName?: string | null
  createdByDept?: string | null
  createdByDisplay?: string | null
}

export interface OrderQuery {
  shopId?: number
  status?: string
  /** 订单号/平台单号/客户名/电话模糊匹配 */
  keyword?: string
  channelId?: number
  /** yyyy-MM-dd，含当日全天 */
  dateFrom?: string
  dateTo?: string
  orderType?: string
  /** UMC 用户 ID（如李四=3） */
  createdBy?: number
  /** 自定义筛选规则 JSON（后端白名单表达式） */
  rules?: string
  /** 单列排序字段：orderDate / dueAt / shippedAt / completedAt */
  sortBy?: string
  sortDir?: 'asc' | 'desc'
  /** 组合排序样板：due-soon（最近到期·未履约优先）/ due-late（最晚到期·未履约优先）/ shipped-recent（最近履约·已履约优先） */
  sortPreset?: string
  pageNum: number
  pageSize: number
}

export async function getOrders(params: OrderQuery): Promise<PagedResult<Order>> {
  return unwrap(await http.get<ApiResponse<PagedResult<Order>>>('/order', { params }))
}

/** 调整订单履约截止时间（传 null 清空） */
export async function updateOrderFulfillmentDue(id: number, dueAt: string | null): Promise<Order> {
  return unwrap(await http.put<ApiResponse<Order>>(`/order/${id}/fulfillment-due`, { dueAt }))
}

export async function getOrder(id: number): Promise<Order> {
  return unwrap(await http.get<ApiResponse<Order>>(`/order/${id}`))
}

export interface FulfillmentSummary {
  orderId: number
  platformOrderNo: string | null
  wmsOutboundOrderId: number | null
  carrier: string | null
  trackingNo: string | null
  trackingStatus: string | null
  shippedAt: string | null
  hasFulfillment: boolean
  links: RelatedLink[]
}

export interface RelatedLink {
  system: string
  type: string
  id: string | null
  label: string
  url: string | null
}

export async function getOrderFulfillment(id: number): Promise<FulfillmentSummary> {
  return unwrap(await http.get<ApiResponse<FulfillmentSummary>>(`/order/${id}/fulfillment`))
}

// ── YE-28 履约详情：WMS 齐套 + MES 排产 ──────────────────────────
export interface ShortageBrief {
  materialCode: string
  materialName: string
  unit: string
  required: number
  available: number
  shortage: number
}
export interface KittingBrief {
  ok: boolean
  rate: number
  complete: boolean
  totalLines: number
  satisfiedLines: number
  shortages: ShortageBrief[]
  error: string | null
}
export interface ScheduleBrief {
  ok: boolean
  hasSchedule: boolean
  earliestStart: string | null
  latestEnd: string | null
  timelineStatus: string | null
  workOrderCount: number
  error: string | null
}
export interface FulfillmentLine {
  skuCode: string
  productName: string
  quantity: number
  kitting: KittingBrief
  schedule: ScheduleBrief
}
export interface FulfillmentOverall {
  allComplete: boolean
  anyShortage: boolean
  degradedCount: number
  earliestStart: string | null
  latestEnd: string | null
  /** 正常返回但无 BOM 明细（totalLines=0）的订单行数；无 BOM 不等于齐套 */
  noBomCount: number
}
export interface FulfillmentDetail {
  fulfillment: Omit<FulfillmentSummary, 'links'>
  lines: FulfillmentLine[]
  overall: FulfillmentOverall
}

export async function getFulfillmentDetail(id: number): Promise<FulfillmentDetail> {
  return unwrap(await http.get<ApiResponse<FulfillmentDetail>>(`/order/${id}/fulfillment-detail`))
}

export async function payOrder(id: number, amount: number): Promise<Order> {
  return unwrap(await http.put<ApiResponse<Order>>(`/order/${id}/pay`, { amount }))
}

export async function pushWms(id: number): Promise<Order> {
  return unwrap(await http.put<ApiResponse<Order>>(`/order/${id}/push-wms`))
}

export async function cancelOrder(id: number, reason: string): Promise<Order> {
  return unwrap(await http.put<ApiResponse<Order>>(`/order/${id}/cancel`, { reason }))
}

export async function activatePresale(id: number): Promise<Order> {
  return unwrap(await http.put<ApiResponse<Order>>(`/order/${id}/activate-presale`))
}

// ── 订单层人工拆合单与血缘 ────────────────────────────────────
export interface OrderLineage {
  lineageId: number
  operationId: string
  action: 'split' | 'merge'
  groupNo: string
  sourceOrderIds: number[]
  resultOrderIds: number[]
  sourceOrderNos: string[]
  resultOrderNos: string[]
  reason: string | null
  operatorId: number
  operatorName: string | null
  snapshotJson: string
  createdAt: string
}

export async function mergeOrders(data: { orderIds: number[]; reason?: string; clientRequestId?: string }): Promise<Order[]> {
  return unwrap(await http.post<ApiResponse<Order[]>>('/order/merge', data))
}

export async function splitOrder(id: number, data: { groups: { itemIds: number[] }[]; reason?: string; clientRequestId?: string }): Promise<Order[]> {
  return unwrap(await http.post<ApiResponse<Order[]>>(`/order/${id}/split`, data))
}

export async function getOrderLineage(id: number): Promise<OrderLineage[]> {
  return unwrap(await http.get<ApiResponse<OrderLineage[]>>(`/order/${id}/lineage`))
}

export async function getMergeCandidates(id: number): Promise<Order[]> {
  return unwrap(await http.get<ApiResponse<Order[]>>(`/order/${id}/merge-candidates`))
}

// ── 订单规则（FR-04）───────────────────────────────────────────
export interface OrderRule {
  ruleId: number
  ruleName: string
  ruleType: 'merge' | 'split' | 'presale' | 'gift'
  shopId: number | null
  channelId: number | null
  priority: number
  isActive: boolean
  conditionsJson: string
  actionsJson: string
  createdAt: string
  updatedAt: string
}

export interface OrderRuleInput {
  ruleName: string
  ruleType: string
  shopId: number | null
  channelId: number | null
  priority: number
  isActive: boolean
  conditionsJson: string
  actionsJson: string
}

export async function getOrderRules(): Promise<OrderRule[]> {
  return unwrap(await http.get<ApiResponse<OrderRule[]>>('/order-rules'))
}

export async function createOrderRule(data: OrderRuleInput): Promise<OrderRule> {
  return unwrap(await http.post<ApiResponse<OrderRule>>('/order-rules', data))
}

export async function updateOrderRule(id: number, data: OrderRuleInput): Promise<OrderRule> {
  return unwrap(await http.put<ApiResponse<OrderRule>>(`/order-rules/${id}`, data))
}

export async function deleteOrderRule(id: number): Promise<boolean> {
  return unwrap(await http.delete<ApiResponse<boolean>>(`/order-rules/${id}`))
}

// ── 库存分配 / 同步规则（FR-05）────────────────────────────────
export interface InventoryRule {
  ruleId: number
  ruleName: string
  ruleType: 'allocate' | 'sync'
  shopId: number | null
  channelId: number | null
  priority: number
  isActive: boolean
  conditionsJson: string
  actionsJson: string
  version: number
  remark: string | null
  createdAt: string
  updatedAt: string
}

export interface InventoryRuleInput {
  ruleName: string
  ruleType: string
  shopId: number | null
  channelId: number | null
  priority: number
  isActive: boolean
  conditionsJson: string
  actionsJson: string
  remark: string | null
}

export interface InventoryStock {
  stockId: number
  channelSkuCode: string
  plmProductId: number | null
  warehouseCode: string
  availableQty: number
  lockedQty: number
  updatedAt: string
}

export interface InventoryAudit {
  auditId: number
  ruleId: number
  action: string
  version: number
  snapshotJson: string
  operator: string | null
  createdAt: string
}

export async function getInventoryRules(shopId?: number): Promise<InventoryRule[]> {
  return unwrap(await http.get<ApiResponse<InventoryRule[]>>('/inventory/rules', { params: { shopId } }))
}
export async function createInventoryRule(data: InventoryRuleInput): Promise<InventoryRule> {
  return unwrap(await http.post<ApiResponse<InventoryRule>>('/inventory/rules', data))
}
export async function updateInventoryRule(id: number, data: InventoryRuleInput): Promise<InventoryRule> {
  return unwrap(await http.put<ApiResponse<InventoryRule>>(`/inventory/rules/${id}`, data))
}
export async function deleteInventoryRule(id: number): Promise<boolean> {
  return unwrap(await http.delete<ApiResponse<boolean>>(`/inventory/rules/${id}`))
}
export async function getInventoryAudit(ruleId: number): Promise<InventoryAudit[]> {
  return unwrap(await http.get<ApiResponse<InventoryAudit[]>>(`/inventory/rules/${ruleId}/audit`))
}
export async function getInventoryStocks(skuCode?: string): Promise<InventoryStock[]> {
  return unwrap(await http.get<ApiResponse<InventoryStock[]>>('/inventory/stocks', { params: { skuCode } }))
}
export async function upsertInventoryStock(data: {
  channelSkuCode: string; plmProductId: number | null; warehouseCode: string; availableQty: number; lockedQty: number
}): Promise<boolean> {
  return unwrap(await http.post<ApiResponse<boolean>>('/inventory/stocks', data))
}
export async function applyWmsStock(data: {
  channelSkuCode: string; warehouseCode: string; availableQty: number; plmProductId: number | null
}): Promise<boolean> {
  return unwrap(await http.post<ApiResponse<boolean>>('/inventory/wms/apply', data))
}
export async function pushChannelStock(shopId: number, skuCodes?: string[]): Promise<{
  channelSkuCode: string; quantity: number; success: boolean; message: string
}[]> {
  return unwrap(await http.post<ApiResponse<{ channelSkuCode: string; quantity: number; success: boolean; message: string }[]>>(
    `/inventory/push/${shopId}`, { skuCodes }))
}

export interface InventorySyncEvent {
  eventId: number
  shopId: number
  channelSkuCode: string
  quantity: number
  status: string
  retryCount: number
  nextRetryAt: string | null
  leaseUntil: string | null
  errorMessage: string | null
  ruleId: number | null
  createdAt: string
  updatedAt: string
}

export async function getInventorySyncEvents(shopId?: number, status?: string): Promise<InventorySyncEvent[]> {
  return unwrap(await http.get<ApiResponse<InventorySyncEvent[]>>('/inventory/sync-events', { params: { shopId, status } }))
}
export async function retryInventorySyncEvent(id: number): Promise<boolean> {
  return unwrap(await http.post<ApiResponse<boolean>>(`/inventory/sync-events/${id}/retry`, {}))
}

// ── 风控（FR-08）───────────────────────────────────────────────
export interface RiskBlacklist {
  blacklistId: number
  matchType: string
  matchValue: string
  reason: string | null
  isActive: boolean
  expiresAt: string | null
  createdBy: string | null
  createdAt: string
}
export interface RiskRule {
  ruleId: number
  ruleName: string
  ruleType: string
  shopId: number | null
  priority: number
  isActive: boolean
  action: string
  conditionsJson: string
  createdAt: string
  updatedAt: string
}
export interface RiskReview {
  reviewId: number
  orderId: number
  source: string
  reason: string
  status: string
  operator: string | null
  operatorNote: string | null
  createdAt: string
  reviewedAt: string | null
}

export async function getBlacklist(matchType?: string): Promise<RiskBlacklist[]> {
  return unwrap(await http.get<ApiResponse<RiskBlacklist[]>>('/risk/blacklist', { params: { matchType } }))
}
export async function addBlacklist(data: {
  matchType: string; matchValue: string; reason?: string; expiresAt?: string | null
}): Promise<RiskBlacklist> {
  return unwrap(await http.post<ApiResponse<RiskBlacklist>>('/risk/blacklist', data))
}
export async function deleteBlacklist(id: number): Promise<boolean> {
  return unwrap(await http.delete<ApiResponse<boolean>>(`/risk/blacklist/${id}`))
}
export async function getRiskRules(ruleType?: string): Promise<RiskRule[]> {
  return unwrap(await http.get<ApiResponse<RiskRule[]>>('/risk/rules', { params: { ruleType } }))
}
export async function createRiskRule(data: {
  ruleName: string; ruleType: string; shopId: number | null; priority: number;
  isActive: boolean; action: string; conditionsJson: string
}): Promise<RiskRule> {
  return unwrap(await http.post<ApiResponse<RiskRule>>('/risk/rules', data))
}
export async function deleteRiskRule(id: number): Promise<boolean> {
  return unwrap(await http.delete<ApiResponse<boolean>>(`/risk/rules/${id}`))
}
export async function getRiskReviews(status?: string): Promise<RiskReview[]> {
  return unwrap(await http.get<ApiResponse<RiskReview[]>>('/risk/reviews', { params: { status } }))
}
export async function approveRiskReview(id: number, note: string): Promise<RiskReview> {
  return unwrap(await http.post<ApiResponse<RiskReview>>(`/risk/reviews/${id}/approve`, { note }))
}
export async function rejectRiskReview(id: number, note: string): Promise<RiskReview> {
  return unwrap(await http.post<ApiResponse<RiskReview>>(`/risk/reviews/${id}/reject`, { note }))
}

// ── 售后 ──────────────────────────────────────────────────────
export interface AfterSaleItem {
  itemId: number
  afterSaleId: number
  orderItemId: number | null
  channelSkuCode: string
  plmProductId: number | null
  productName: string
  quantity: number
  amount: number
}

export interface AfterSale {
  afterSaleId: number
  afterSaleNo: string
  orderId: number
  afterSaleType: string
  amount: number
  reason: string
  status: string
  customerNote: string | null
  operatorNote: string | null
  financeVoucherNo: string | null
  wmsOutboundOrderId: number | null
  approvedAt: string | null
  completedAt: string | null
  items?: AfterSaleItem[]
  createdAt: string
  /** V2 P1：由 OMS 后端聚合 UMC 用户主数据，UMC 不可达时为 null */
  createdByName?: string | null
  createdByDept?: string | null
  createdByDisplay?: string | null
}

export interface AfterSaleAudit {
  auditId: number
  afterSaleId: number
  fromStatus: string
  toStatus: string
  action: string
  operator: string | null
  note: string | null
  createdAt: string
}

export async function getAfterSales(status?: string, type?: string): Promise<AfterSale[]> {
  return unwrap(await http.get<ApiResponse<AfterSale[]>>('/after-sale', { params: { status, type } }))
}

export async function getAfterSale(id: number): Promise<AfterSale> {
  return unwrap(await http.get<ApiResponse<AfterSale>>(`/after-sale/${id}`))
}

export async function getAfterSaleAudit(id: number): Promise<AfterSaleAudit[]> {
  return unwrap(await http.get<ApiResponse<AfterSaleAudit[]>>(`/after-sale/${id}/audit`))
}

export async function createAfterSale(data: {
  orderId: number; type: string; amount: number; reason?: string; note?: string
  items?: { channelSkuCode: string; quantity: number; amount?: number }[]
}): Promise<AfterSale> {
  return unwrap(await http.post<ApiResponse<AfterSale>>('/after-sale', data))
}

export async function approveAfterSale(id: number, note: string): Promise<AfterSale> {
  return unwrap(await http.put<ApiResponse<AfterSale>>(`/after-sale/${id}/approve`, { note }))
}

export async function rejectAfterSale(id: number, note: string): Promise<AfterSale> {
  return unwrap(await http.put<ApiResponse<AfterSale>>(`/after-sale/${id}/reject`, { note }))
}

export async function processAfterSale(id: number, note: string): Promise<AfterSale> {
  return unwrap(await http.put<ApiResponse<AfterSale>>(`/after-sale/${id}/process`, { note }))
}

export async function cancelAfterSale(id: number, note: string): Promise<AfterSale> {
  return unwrap(await http.put<ApiResponse<AfterSale>>(`/after-sale/${id}/cancel`, { note }))
}

export async function completeAfterSale(id: number, financeVoucherNo?: string, wmsOutboundOrderId?: number): Promise<AfterSale> {
  return unwrap(await http.put<ApiResponse<AfterSale>>(`/after-sale/${id}/complete`, {
    financeVoucherNo: financeVoucherNo ?? null, wmsOutboundOrderId: wmsOutboundOrderId ?? null, note: '',
  }))
}

// ── 订单模拟锁库台账 ────────────────────────────────────────────────
export interface OrderLockRow {
  lockId: number
  orderId: number
  orderNo: string
  orderItemId: number
  customerName: string
  orderStatus: string
  channelSkuCode: string
  productName: string
  warehouseCode: string
  quantity: number
  status: string
  lockedAt: string
  expiresAt: string | null
  closedAt: string | null
  remainingSeconds: number | null
  overdueSeconds: number | null
  releaseReason: string | null
  sourceOperationId: string | null
  groupNo: string | null
  operatorName: string | null
  allocationRuleId: number | null
  createdBy: number
  salesName: string
  ownerCompany: string
  ownerDept: string
}

export interface OrderLockSummary {
  heldCount: number
  heldQty: number
  heldSkuCount: number
  expiringSoonCount: number
  expiringSoonQty: number
  overdueCount: number
  overdueQty: number
  cancelledHeldCount: number
  cancelledHeldQty: number
  consumedQty: number
  releasedQty: number
  byReason: Record<string, number>
  topSkus: { skuCode: string; quantity: number; warehouseCount: number }[]
}

export interface OrderLockEvent {
  eventId: number
  lockId: number
  orderId: number
  orderNo: string
  action: string
  fromStatus: string | null
  toStatus: string
  channelSkuCode: string
  warehouseCode: string
  quantity: number
  reason: string | null
  sourceOperationId: string | null
  operatorName: string | null
  snapshotJson: string | null
  createdAt: string
}

export async function getOrderLocks(params?: {
  orderNo?: string; skuCode?: string; warehouseCode?: string; status?: string; orderId?: number
  expiringWithinMinutes?: number; pageNum?: number; pageSize?: number
}): Promise<{ rows: OrderLockRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: OrderLockRow[]; total: number }>>('/order-locks', { params }))
}

export async function getOrderLockSummary(): Promise<OrderLockSummary> {
  return unwrap(await http.get<ApiResponse<OrderLockSummary>>('/order-locks/summary'))
}

export async function getOrderLockEvents(params?: { lockId?: number; orderId?: number }): Promise<OrderLockEvent[]> {
  return unwrap(await http.get<ApiResponse<OrderLockEvent[]>>('/order-locks/events', { params }))
}

export async function renewOrderLock(id: number, expiresInMinutes: number | null): Promise<boolean> {
  return unwrap(await http.post<ApiResponse<boolean>>(`/order-locks/${id}/renew`, { expiresInMinutes }))
}

export async function releaseOrderLocks(orderId: number, data?: {
  reason?: string; cancelOrder?: boolean; force?: boolean
}): Promise<number> {
  return unwrap(await http.post<ApiResponse<number>>(`/order-locks/${orderId}/release`, data ?? {}))
}

export async function reconcileOrderLocks(): Promise<number> {
  return unwrap(await http.post<ApiResponse<number>>('/order-locks/reconcile', {}))
}

export async function expireOrderLocksNow(): Promise<number> {
  return unwrap(await http.post<ApiResponse<number>>('/order-locks/expire-now', {}))
}
