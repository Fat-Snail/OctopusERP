import { computed, type Ref } from 'vue'
import type { FilterField } from '@/lib/filterRules'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'

/** WMS 常见字段中文名（按 camelCase key 匹配） */
const LABELS: Record<string, string> = {
  id: 'ID', code: '编码', name: '名称', status: '状态', type: '类型', remark: '备注',
  createdAt: '创建时间', createdBy: '创建人', createdByName: '创建人', createdByDept: '创建部门',
  createdByDisplay: '创建人显示', updatedAt: '更新时间', completedAt: '完成时间', shippedAt: '发货时间',
  warehouseId: '仓库ID', warehouseCode: '仓库编码', warehouseName: '仓库名称', warehouseType: '仓型',
  location: '位置', locationId: '库位ID', contactPerson: '联系人', contactPhone: '联系电话',
  countryCode: '国家', currencyCode: '币种', timeZone: '时区', customsRegime: '海关监管模式',
  eoriNo: 'EORI号', vatNo: 'VAT号',
  inboundId: '入库单ID', inboundCode: '入库单号', inboundType: '入库类型', expectedDate: '预计到货日',
  receivedAt: '收货时间', supplier: '供应商', purchaseAmount: '采购金额',
  outboundId: '出库单ID', outboundCode: '出库单号', outboundType: '出库类型', recipient: '收件人',
  shipAddress: '收货地址', destinationCountry: '目的国', incoterm: '贸易条款', packageWeight: '实重',
  packageVolume: '体积', parcelCount: '包裹数', estimatedTaxAmount: '预估税额',
  stocktakeId: '盘点单ID', stocktakeCode: '盘点单号', stockType: '库存类型',
  inventoryId: '库存ID', sku: 'SKU', skuCode: 'SKU', productCode: '商品编码', productName: '商品名称',
  spec: '规格', unit: '单位', quantity: '数量', reservedQuantity: '占用数量', lockedQuantity: '锁定数量',
  availableQuantity: '可用数量', safetyStock: '安全库存', stockStatus: '质量状态', customsStatus: '监管状态',
  batchId: '批次ID', batchCode: '批次号', ownerId: '货主ID',
  arrivalId: '到货ID', arrivalCode: '到货号', fabricCode: '面料编码', fabricName: '面料名称',
  colorCode: '色号', expectedQty: '预期数量', receivedQty: '实收数量', actualArrivalDate: '实际到货日',
  labelId: '面单ID', trackingNo: '运单号', carrier: '承运商',
  rmaId: 'RMA ID', rmaNo: 'RMA 单号', returnMode: '退货模式', taxHandling: '税务处理',
  orderNo: '订单号', orderId: '订单ID', customerName: '客户名称',
  asnId: 'ASN ID', asnCode: 'ASN 单号', qty: '数量', amount: '金额',
  score: '评分', level: '等级', rate: '比率', threshold: '阈值', effectiveDate: '生效日期',
  fromDate: '起始日期', toDate: '结束日期', date: '日期', day: '日期',
}

function humanize(key: string): string {
  if (LABELS[key]) return LABELS[key]
  const parts = key.replace(/([a-z0-9])([A-Z])/g, '$1 $2').replace(/_/g, ' ').split(' ')
  return parts.map(p => p.charAt(0).toUpperCase() + p.slice(1)).join('')
}

const DATE_RE = /^\d{4}-\d{2}-\d{2}([T\s]\d{2}:\d{2})?/
const SKIP_KEYS = new Set(['items', 'children', 'capabilities', 'zones', 'locations', '__v_isRef'])

/** 根据已加载行的实际字段推断可筛选字段（用于全量加载列表，零手写 schema） */
export function deriveFieldsFromRows(rows: readonly Record<string, unknown>[]): FilterField[] {
  const sample = rows.slice(0, 30)
  if (sample.length === 0) return []
  const keys: string[] = []
  const seen = new Set<string>()
  for (const row of sample) {
    for (const key of Object.keys(row)) {
      if (seen.has(key) || SKIP_KEYS.has(key)) continue
      seen.add(key)
      keys.push(key)
    }
  }
  const fields: FilterField[] = []
  for (const key of keys) {
    let kind: FilterField['type'] | null = null
    const values: string[] = []
    for (const row of sample) {
      const v = row[key]
      if (v === null || v === undefined) continue
      if (typeof v === 'object') { kind = null; break }
      if (typeof v === 'number') kind = 'number'
      else if (typeof v === 'boolean') kind = 'enum'
      else if (typeof v === 'string') {
        if (DATE_RE.test(v)) kind = 'date'
        else if (kind !== 'number' && kind !== 'date') kind = 'text'
        values.push(v)
      }
    }
    if (!kind) continue
    const distinct = [...new Set(values)]
    if (kind === 'text' && distinct.length > 0 && distinct.length <= 10 && distinct.every(v => v.length <= 24)) {
      kind = 'enum'
    }
    const field: FilterField = { key, label: humanize(key), type: kind }
    if (kind === 'enum' && distinct.length > 0) {
      field.options = distinct.map(v => ({ value: v, label: v }))
    }
    fields.push(field)
  }
  return fields
}

/** 全量列表的通用自定义筛选：字段随当前列表实际行动态生成 */
export function useDynamicLocalCustomFilter<T extends object>(options: {
  rows: Readonly<Ref<T[]>>
  pageKey: string
  tabPath?: string
}) {
  const fields = computed(() =>
    deriveFieldsFromRows(options.rows.value as unknown as readonly Record<string, unknown>[])
  )
  const filter = useLocalCustomFilter({
    rows: options.rows,
    fields,
    pageKey: options.pageKey,
    tabPath: options.tabPath,
  })
  return { ...filter, fields }
}

/** 分页列表字段白名单：仅包含 WMS 后端实体标量属性，保证前后端语义一致 */
export const WMS_PAGED_FIELDS: Record<string, FilterField[]> = {
  inbound: [
    { key: 'inboundCode', label: '入库单号', type: 'text' },
    { key: 'inboundType', label: '入库类型', type: 'text' },
    { key: 'warehouseId', label: '仓库ID', type: 'number' },
    { key: 'status', label: '状态', type: 'enum', options: [
      { value: 'pending', label: '待收货' }, { value: 'received', label: '已收货' },
      { value: 'cancelled', label: '已取消' },
    ] },
    { key: 'stockType', label: '库存类型', type: 'text' },
    { key: 'supplier', label: '供应商', type: 'text' },
    { key: 'remark', label: '备注', type: 'text' },
    { key: 'createdByName', label: '创建人', type: 'text' },
    { key: 'createdAt', label: '创建时间', type: 'date' },
    { key: 'receivedAt', label: '收货时间', type: 'date' },
  ],
  inventory: [
    { key: 'inventoryId', label: '库存ID', type: 'number' },
    { key: 'warehouseId', label: '仓库ID', type: 'number' },
    { key: 'productName', label: '商品名称', type: 'text' },
    { key: 'productCode', label: '商品编码', type: 'text' },
    { key: 'spec', label: '规格', type: 'text' },
    { key: 'unit', label: '单位', type: 'text' },
    { key: 'stockStatus', label: '质量状态', type: 'text' },
    { key: 'customsStatus', label: '监管状态', type: 'text' },
    { key: 'quantity', label: '数量', type: 'number' },
    { key: 'lockedQuantity', label: '锁定数量', type: 'number' },
    { key: 'safetyStock', label: '安全库存', type: 'number' },
    { key: 'averageCost', label: '平均成本', type: 'number' },
    { key: 'updatedAt', label: '更新时间', type: 'date' },
  ],
  outbound: [
    { key: 'outboundCode', label: '出库单号', type: 'text' },
    { key: 'outboundType', label: '出库类型', type: 'text' },
    { key: 'warehouseId', label: '仓库ID', type: 'number' },
    { key: 'status', label: '状态', type: 'enum', options: [
      { value: 'pending', label: '待出库' }, { value: 'picked', label: '已拣货' },
      { value: 'shipped', label: '已发货' }, { value: 'cancelled', label: '已取消' },
    ] },
    { key: 'stockType', label: '库存类型', type: 'text' },
    { key: 'recipient', label: '收件人', type: 'text' },
    { key: 'shipAddress', label: '收货地址', type: 'text' },
    { key: 'remark', label: '备注', type: 'text' },
    { key: 'createdByName', label: '创建人', type: 'text' },
    { key: 'createdAt', label: '创建时间', type: 'date' },
    { key: 'shippedAt', label: '发货时间', type: 'date' },
  ],
  stocktake: [
    { key: 'stocktakeCode', label: '盘点单号', type: 'text' },
    { key: 'warehouseId', label: '仓库ID', type: 'number' },
    { key: 'status', label: '状态', type: 'text' },
    { key: 'stockType', label: '库存类型', type: 'text' },
    { key: 'remark', label: '备注', type: 'text' },
    { key: 'createdByName', label: '创建人', type: 'text' },
    { key: 'createdAt', label: '创建时间', type: 'date' },
    { key: 'completedAt', label: '完成时间', type: 'date' },
  ],
  warehouse: [
    { key: 'warehouseCode', label: '仓库编码', type: 'text' },
    { key: 'warehouseName', label: '仓库名称', type: 'text' },
    { key: 'status', label: '状态', type: 'text' },
    { key: 'warehouseType', label: '仓型', type: 'text' },
    { key: 'countryCode', label: '国家', type: 'text' },
    { key: 'currencyCode', label: '币种', type: 'text' },
    { key: 'timeZone', label: '时区', type: 'text' },
    { key: 'customsRegime', label: '海关监管模式', type: 'text' },
    { key: 'eoriNo', label: 'EORI号', type: 'text' },
    { key: 'vatNo', label: 'VAT号', type: 'text' },
    { key: 'createdAt', label: '创建时间', type: 'date' },
  ],
}
