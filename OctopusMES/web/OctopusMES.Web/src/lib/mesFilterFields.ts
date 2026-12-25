import type { FilterField } from '@/lib/filterRules'

const boolOptions = [{ value: 'true', label: '是' }, { value: 'false', label: '否' }]

export const WORK_ORDER_FIELDS: FilterField[] = [
  { key: 'workOrderCode', label: '工单号', type: 'text' },
  { key: 'productName', label: '产品', type: 'text' },
  { key: 'plmProductId', label: 'PLM 商品 ID', type: 'number' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'plannedQuantity', label: '计划数量', type: 'number' },
  { key: 'completedQuantity', label: '完工数量', type: 'number' },
  { key: 'createdByName', label: '创建人', type: 'text' },
  { key: 'plannedStartDate', label: '计划开始', type: 'date' },
  { key: 'plannedEndDate', label: '计划结束', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const PURCHASE_FIELDS: FilterField[] = [
  { key: 'purchaseCode', label: '采购单号', type: 'text' },
  { key: 'supplierId', label: '供应商 ID', type: 'number' },
  { key: 'supplierName', label: '供应商', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'totalAmount', label: '金额', type: 'number' },
  { key: 'oaApprovalId', label: 'OA 审批 ID', type: 'number' },
  { key: 'wmsInboundOrderId', label: 'WMS 入库单', type: 'number' },
  { key: 'createdByName', label: '创建人', type: 'text' },
  { key: 'expectedDate', label: '预计到货', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const SUPPLIER_FIELDS: FilterField[] = [
  { key: 'supplierCode', label: '供应商编码', type: 'text' },
  { key: 'supplierName', label: '供应商名称', type: 'text' },
  { key: 'contactPerson', label: '联系人', type: 'text' },
  { key: 'contactPhone', label: '联系电话', type: 'text' },
  { key: 'category', label: '品类', type: 'text' },
  { key: 'level', label: '等级', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const SUPPLIER_SCORECARD_FIELDS: FilterField[] = [
  { key: 'supplierCode', label: '供应商编码', type: 'text' },
  { key: 'supplierName', label: '供应商名称', type: 'text' },
  { key: 'category', label: '品类', type: 'text' },
  { key: 'level', label: '等级', type: 'number' },
  { key: 'poCount', label: '采购单数', type: 'number' },
  { key: 'totalAmount', label: '采购金额', type: 'number' },
  { key: 'onTimeRate', label: '交期达成率', type: 'number' },
  { key: 'qualityRate', label: '质量合格率', type: 'number' },
  { key: 'exceptionCount', label: '异常次数', type: 'number' },
]

export const IQC_FIELDS: FilterField[] = [
  { key: 'inspectionCode', label: '检验单号', type: 'text' },
  { key: 'purchaseCode', label: '采购单号', type: 'text' },
  { key: 'supplierName', label: '供应商', type: 'text' },
  { key: 'defectType', label: '缺陷类型', type: 'text' },
  { key: 'disposition', label: '处置方式', type: 'text' },
  { key: 'inspectedQty', label: '检验数量', type: 'number' },
  { key: 'qualifiedQty', label: '合格数量', type: 'number' },
  { key: 'defectQty', label: '不良数量', type: 'number' },
  { key: 'hasException', label: '有异常', type: 'enum', options: boolOptions },
  { key: 'remark', label: '备注', type: 'text' },
  { key: 'inspectedAt', label: '检验日期', type: 'date' },
  { key: 'replacementDueDate', label: '补货截止', type: 'date' },
]

export const RFQ_FIELDS: FilterField[] = [
  { key: 'rfqCode', label: '询价单号', type: 'text' },
  { key: 'title', label: '标题', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'buyerName', label: '采购员', type: 'text' },
  { key: 'estFirstBatchQty', label: '首批预估量', type: 'number' },
  { key: 'estAnnualQty', label: '年度预估量', type: 'number' },
  { key: 'itemCount', label: '明细数', type: 'number' },
  { key: 'quoteCount', label: '报价数', type: 'number' },
  { key: 'awardSupplierName', label: '中标供应商', type: 'text' },
  { key: 'requiredDate', label: '需求日期', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'updatedAt', label: '更新日期', type: 'date' },
]

export const TOOLING_FIELDS: FilterField[] = [
  { key: 'toolingCode', label: '模具编码', type: 'text' },
  { key: 'name', label: '模具名称', type: 'text' },
  { key: 'toolingType', label: '类型', type: 'text' },
  { key: 'materialCode', label: '物料编码', type: 'text' },
  { key: 'supplierName', label: '供应商', type: 'text' },
  { key: 'ownership', label: '归属', type: 'text' },
  { key: 'amortizeMode', label: '摊销方式', type: 'text' },
  { key: 'cost', label: '成本', type: 'number' },
  { key: 'usedShots', label: '已用模次', type: 'number' },
  { key: 'lifeShots', label: '寿命模次', type: 'number' },
  { key: 'lifeRemainingPct', label: '剩余寿命%', type: 'number' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'remark', label: '备注', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const MRP_FIELDS: FilterField[] = [
  { key: 'runCode', label: '运算编号', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'demandLineCount', label: '需求行数', type: 'number' },
  { key: 'suggestionCount', label: '建议数', type: 'number' },
  { key: 'createdBy', label: '创建人 ID', type: 'number' },
  { key: 'asOfUtc', label: '基准时间', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const GARMENT_TEAM_FIELDS: FilterField[] = [
  { key: 'teamCode', label: '组编码', type: 'text' },
  { key: 'teamName', label: '组名称', type: 'text' },
  { key: 'groupLabel', label: '分组', type: 'text' },
  { key: 'leader', label: '组长', type: 'text' },
  { key: 'isOutsource', label: '外协', type: 'enum', options: boolOptions },
  { key: 'outsourcePartnerName', label: '外协伙伴', type: 'text' },
  { key: 'headcount', label: '人数', type: 'number' },
  { key: 'status', label: '状态', type: 'text' },
]
