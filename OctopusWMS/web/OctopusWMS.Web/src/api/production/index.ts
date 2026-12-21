import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

// YE-35 生产仓（蔡明）：五大环节 + 看板。读端点全员开放，写端点需 wms:production:manage。
function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

const putawayHttp = createAuthedHttp('/api/putaway')
const pickingHttp = createAuthedHttp('/api/production-picking')
const lineSideHttp = createAuthedHttp('/api/line-side')
const returnHttp = createAuthedHttp('/api/material-return')
const remnantHttp = createAuthedHttp('/api/remnant')
const countHttp = createAuthedHttp('/api/cycle-count')
const boardHttp = createAuthedHttp('/api/production-board')

// ── 类型 ─────────────────────────────────────────────────────
export interface PutawayTask {
  putawayId: number; taskNo: string; warehouseId: number; sourceType: string; sourceRefNo: string | null
  productCode: string; productName: string; spec: string | null; unit: string | null; quantity: number
  fromLocationId: number | null; recommendedLocationId: number; actualLocationId: number | null
  status: string; operatorId: number | null; remark: string | null; createdAt: string; completedAt: string | null
}
export interface PickWaveItem {
  itemId: number; waveId: number; materialCode: string; materialName: string; unit: string | null
  requiredQty: number; pickedQty: number; sourceLocationId: number | null
  remnantQty: number; remnantId: number | null; lockedQty: number; scannedAt: string | null
}
export interface PickWave {
  waveId: number; waveNo: string; warehouseId: number; mesWorkOrderId: number | null
  workOrderCode: string; skuCode: string; productName: string; plannedQty: number; status: string
  feedDocNo: string | null; createdBy: number; createdAt: string; handoverAt: string | null
  remark: string | null; items: PickWaveItem[]
}
export interface KittingLine {
  materialCode: string; materialName: string; unit: string
  required: number; available: number; shortage: number; satisfied: boolean
}
export interface KittingBoardRow {
  workOrderCode: string; mesWorkOrderId: number; skuCode: string; productName: string; workshop: string
  plannedQty: number; plannedStart: string; status: string; kittingRate: number; kittingComplete: boolean
  light: 'green' | 'yellow' | 'red'; totalLines: number; satisfiedLines: number
  shortages: KittingLine[]; lines: KittingLine[]
  latestWave: { waveId: number; waveNo: string; status: string; feedDocNo: string | null; createdAt: string; handoverAt: string | null } | null
}
export interface LineSideRuleRow {
  ruleId: number; warehouseId: number; locationId: number; locationCode: string | null
  materialCode: string; materialName: string; unit: string | null
  minQty: number; maxQty: number; triggerMode: string; isActive: boolean
  currentQty: number; belowMin: boolean
  pendingJit: { jitId: number; jitNo: string; quantity: number } | null
}
export interface JitReplenishment {
  jitId: number; jitNo: string; sourceWarehouseId: number; targetWarehouseId: number; targetLocationId: number
  materialCode: string; materialName: string; unit: string | null; quantity: number
  triggerType: string; triggerRefNo: string | null; status: string; operatorId: number | null
  remark: string | null; createdAt: string; deliveredAt: string | null
}
export interface MaterialReturnItem {
  itemId: number; returnId: number; materialCode: string; materialName: string; unit: string | null
  issuedQty: number; consumedQty: number; expectedRemnantQty: number; returnedQty: number; diffQty: number
  overConsumption: boolean; overConsumptionReason: string | null; remnantQty: number; remnantCode: string | null
  receivedAt: string | null
}
export interface MaterialReturn {
  returnId: number; returnNo: string; warehouseId: number; mesWorkOrderId: number | null
  workOrderCode: string; workshop: string; completedQty: number; status: string
  createdBy: number; createdAt: string; closedAt: string | null; remark: string | null; items: MaterialReturnItem[]
}
export interface Remnant {
  remnantId: number; remnantCode: string; materialCode: string; materialName: string
  spec: string | null; unit: string | null; quantity: number; reservedQty: number; freeQty: number
  warehouseId: number; locationId: number; locationCode: string | null; sourceReturnNo: string | null
  status: string; createdAt: string; updatedAt: string
}
export interface CycleCountItem {
  itemId: number; countId: number; locationId: number; locationCode: string
  plmProductId: number | null; productCode: string | null; productName: string; unit: string | null
  bookQty: number; actualQty: number; diffQty: number; diffReason: string | null; refDocNo: string | null
  countedBy: number | null; countedAt: string | null; adjustId: number | null
}
export interface CycleCount {
  countId: number; countNo: string; warehouseId: number; abcClass: string; frequencyDays: number
  dueDate: string; status: string; createdBy: number; createdAt: string; closedAt: string | null
  remark: string | null; items: CycleCountItem[]
}
export interface StockAdjustItem {
  adjustItemId: number; adjustId: number; locationId: number | null; plmProductId: number | null
  productCode: string | null; productName: string; unit: string | null; diffQty: number
  reason: string | null; refDocNo: string | null
}
export interface StockAdjust {
  adjustId: number; adjustNo: string; warehouseId: number; sourceType: string; sourceRefNo: string | null
  status: string; createdBy: number; createdAt: string; appliedBy: number | null; appliedAt: string | null
  remark: string | null; items: StockAdjustItem[]
}
export interface BoardException { type: string; severity: string; message: string; refNo: string | null }
export interface BoardStep { step: number; title: string; pending: number; doneToday: number }
export interface BoardMovement {
  ledgerId: number; warehouseId: number; productName: string; stockType: string
  changeType: string; quantity: number; balanceAfter: number; refType: string; refNo: string
  operatorId: number | null; remark: string | null; createdAt: string
}
export interface ProductionBoard {
  generatedAt: string
  steps: BoardStep[]
  kitting: { rows: KittingBoardRow[]; total: number }
  putaway: { pending: number; doneToday: number; rows: PutawayTask[] }
  waves: { active: number; handedToday: number }
  lineSide: { rows: LineSideRuleRow[]; total: number }
  jit: { pending: number; doneToday: number }
  returns: { open: number; closedToday: number; overConsumptionItems: MaterialReturnItem[] }
  remnants: { inStockCount: number; inStockQty: number }
  counts: { open: number; diffPending: number; closedToday: number; adjustPending: number }
  repeatDiffAlerts: { rows: { productCode: string; productName: string; occurrences: number; lastDiffQty: number; totalDiffQty: number }[]; total: number }
  exceptions: BoardException[]
  recentMovements: BoardMovement[]
}
export interface Rows<T> { rows: T[]; total: number }

// ── ① 上架 ───────────────────────────────────────────────────
export async function listPutaways(warehouseId?: number, status?: string): Promise<Rows<PutawayTask>> {
  return unwrap(await putawayHttp.get<ApiResponse<Rows<PutawayTask>>>('', { params: { warehouseId, status } }))
}
export async function scanPutaway(id: number, locationCode: string, productCode: string): Promise<PutawayTask> {
  return unwrap(await putawayHttp.post<ApiResponse<PutawayTask>>(`/${id}/scan`, { locationCode, productCode }))
}
export async function cancelPutaway(id: number): Promise<PutawayTask> {
  return unwrap(await putawayHttp.post<ApiResponse<PutawayTask>>(`/${id}/cancel`))
}

// ── ② 齐套发料 ───────────────────────────────────────────────
export async function getKittingBoard(warehouseId?: number): Promise<{ rows: KittingBoardRow[]; total: number }> {
  return unwrap(await pickingHttp.get<ApiResponse<{ rows: KittingBoardRow[]; total: number }>>('/kitting-board', { params: { warehouseId } }))
}
export async function listWaves(warehouseId?: number, status?: string): Promise<Rows<PickWave>> {
  return unwrap(await pickingHttp.get<ApiResponse<Rows<PickWave>>>('/waves', { params: { warehouseId, status } }))
}
export async function releaseWave(warehouseId: number, workOrderCode: string, plannedQty?: number): Promise<PickWave> {
  return unwrap(await pickingHttp.post<ApiResponse<PickWave>>('/waves/release', { warehouseId, workOrderCode, plannedQty }))
}
export async function scanPick(waveId: number, materialCode: string, quantity: number): Promise<PickWave> {
  return unwrap(await pickingHttp.post<ApiResponse<PickWave>>(`/waves/${waveId}/scan-pick`, { materialCode, quantity }))
}
export async function handoverWave(waveId: number, feedDocNo: string): Promise<PickWave> {
  return unwrap(await pickingHttp.post<ApiResponse<PickWave>>(`/waves/${waveId}/handover`, { feedDocNo }))
}
export async function cancelWave(waveId: number): Promise<PickWave> {
  return unwrap(await pickingHttp.post<ApiResponse<PickWave>>(`/waves/${waveId}/cancel`))
}

// ── ③ 线边补料 ───────────────────────────────────────────────
export async function listLineSideRules(warehouseId?: number): Promise<Rows<LineSideRuleRow>> {
  return unwrap(await lineSideHttp.get<ApiResponse<Rows<LineSideRuleRow>>>('/rules', { params: { warehouseId } }))
}
export async function checkLineSideTriggers(warehouseId?: number): Promise<{ rows: LineSideRuleRow[]; created: JitReplenishment[] }> {
  return unwrap(await lineSideHttp.post<ApiResponse<{ rows: LineSideRuleRow[]; created: JitReplenishment[] }>>('/check-triggers', null, { params: { warehouseId } }))
}
export async function listJit(warehouseId?: number, status?: string): Promise<Rows<JitReplenishment>> {
  return unwrap(await lineSideHttp.get<ApiResponse<Rows<JitReplenishment>>>('/jit', { params: { warehouseId, status } }))
}
export async function deliverJit(id: number, locationCode: string, materialCode: string): Promise<JitReplenishment> {
  return unwrap(await lineSideHttp.post<ApiResponse<JitReplenishment>>(`/jit/${id}/deliver`, { locationCode, materialCode }))
}
export async function cancelJit(id: number): Promise<JitReplenishment> {
  return unwrap(await lineSideHttp.post<ApiResponse<JitReplenishment>>(`/jit/${id}/cancel`))
}

// ── ④ 退料与余料 ─────────────────────────────────────────────
export async function listReturns(warehouseId?: number, status?: string): Promise<Rows<MaterialReturn>> {
  return unwrap(await returnHttp.get<ApiResponse<Rows<MaterialReturn>>>('', { params: { warehouseId, status } }))
}
export async function createReturn(warehouseId: number, workOrderCode: string, completedQty: number): Promise<MaterialReturn> {
  return unwrap(await returnHttp.post<ApiResponse<MaterialReturn>>('', { warehouseId, workOrderCode, completedQty }))
}
export async function scanReceive(id: number, materialCode: string, quantity: number): Promise<MaterialReturn> {
  return unwrap(await returnHttp.post<ApiResponse<MaterialReturn>>(`/${id}/scan-receive`, { materialCode, quantity }))
}
export interface CloseReturnItem { materialCode: string; overConsumptionReason?: string; remnantQty?: number; remnantSpec?: string }
export async function closeReturn(id: number, items: CloseReturnItem[]): Promise<{ return: MaterialReturn; warnings: string[] }> {
  return unwrap(await returnHttp.post<ApiResponse<{ return: MaterialReturn; warnings: string[] }>>(`/${id}/close`, { items }))
}
export async function listRemnants(warehouseId?: number, status?: string): Promise<Rows<Remnant>> {
  return unwrap(await remnantHttp.get<ApiResponse<Rows<Remnant>>>('', { params: { warehouseId, status } }))
}

// ── ⑤ 循环盘点 ───────────────────────────────────────────────
export async function listCounts(warehouseId?: number, status?: string): Promise<Rows<CycleCount>> {
  return unwrap(await countHttp.get<ApiResponse<Rows<CycleCount>>>('', { params: { warehouseId, status } }))
}
export async function generateCount(warehouseId: number, abcClass: string): Promise<CycleCount> {
  return unwrap(await countHttp.post<ApiResponse<CycleCount>>('/generate', { warehouseId, abcClass }))
}
export async function submitCount(id: number, items: { itemId: number; actualQty: number }[]): Promise<CycleCount> {
  return unwrap(await countHttp.post<ApiResponse<CycleCount>>(`/${id}/submit`, { items }))
}
export async function confirmDiff(id: number, items: { itemId: number; diffReason: string; refDocNo?: string }[]): Promise<{ count: CycleCount; adjust: StockAdjust }> {
  return unwrap(await countHttp.post<ApiResponse<{ count: CycleCount; adjust: StockAdjust }>>(`/${id}/confirm-diff`, { items }))
}
export async function listAdjusts(warehouseId?: number, status?: string): Promise<Rows<StockAdjust>> {
  return unwrap(await countHttp.get<ApiResponse<Rows<StockAdjust>>>('/adjusts', { params: { warehouseId, status } }))
}
export async function applyAdjust(id: number): Promise<StockAdjust> {
  return unwrap(await countHttp.post<ApiResponse<StockAdjust>>(`/adjusts/${id}/apply`))
}

// ── 看板 ─────────────────────────────────────────────────────
export async function getProductionBoard(warehouseId?: number): Promise<ProductionBoard> {
  return unwrap(await boardHttp.get<ApiResponse<ProductionBoard>>('', { params: { warehouseId } }))
}