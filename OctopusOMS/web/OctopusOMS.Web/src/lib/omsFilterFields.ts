import type { FilterField } from '@/lib/filterRules'

const boolOptions = [
  { value: 'true', label: '是' },
  { value: 'false', label: '否' },
]

/** 订单管理（后端白名单动态条件，字段与 OmsFilterSpecs.Orders 对齐） */
export const ORDER_FIELDS: FilterField[] = [
  { key: 'orderNo', label: '订单号', type: 'text' },
  { key: 'platformOrderNo', label: '平台单号', type: 'text' },
  { key: 'customerName', label: '客户', type: 'text' },
  { key: 'customerPhone', label: '客户电话', type: 'text' },
  { key: 'status', label: '状态', type: 'enum', options: [
    { value: 'created', label: '已创建' }, { value: 'presale', label: '预售中' },
    { value: 'paid', label: '已支付' }, { value: 'processing', label: '处理中' },
    { value: 'shipped', label: '已发货' }, { value: 'completed', label: '已完成' },
    { value: 'cancelled', label: '已取消' }, { value: 'refunded', label: '已退款' },
    { value: 'risk_hold', label: '风控待复核' },
  ] },
  { key: 'orderType', label: '订单类型', type: 'enum', options: [
    { value: 'normal', label: '普通' }, { value: 'presale', label: '预售' },
    { value: 'merged', label: '合单' }, { value: 'split', label: '拆单' },
  ] },
  { key: 'currency', label: '币种', type: 'text' },
  { key: 'destinationCountry', label: '目的国', type: 'text' },
  { key: 'warehouseCode', label: '仓库编码', type: 'text' },
  { key: 'carrier', label: '承运商', type: 'text' },
  { key: 'trackingStatus', label: '物流状态', type: 'text' },
  { key: 'shopId', label: '店铺 ID', type: 'number' },
  { key: 'channelId', label: '渠道 ID', type: 'number' },
  { key: 'totalAmount', label: '订单金额', type: 'number' },
  { key: 'paidAmount', label: '实付金额', type: 'number' },
  { key: 'orderDate', label: '下单日期', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'paidAt', label: '支付日期', type: 'date' },
  { key: 'shippedAt', label: '发货日期', type: 'date' },
]

export const CHANNEL_FIELDS: FilterField[] = [
  { key: 'channelCode', label: '渠道编码', type: 'text' },
  { key: 'channelName', label: '渠道名称', type: 'text' },
  { key: 'channelType', label: '渠道类型', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'remark', label: '备注', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const SHOP_FIELDS: FilterField[] = [
  { key: 'shopCode', label: '店铺编码', type: 'text' },
  { key: 'shopName', label: '店铺名称', type: 'text' },
  { key: 'region', label: '区域', type: 'text' },
  { key: 'currency', label: '币种', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const MAPPING_FIELDS: FilterField[] = [
  { key: 'channelSkuCode', label: '渠道 SKU', type: 'text' },
  { key: 'channelId', label: '渠道 ID', type: 'number' },
  { key: 'plmProductId', label: 'PLM 商品 ID', type: 'number' },
  { key: 'note', label: '备注', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const AFTER_SALE_FIELDS: FilterField[] = [
  { key: 'afterSaleNo', label: '售后单号', type: 'text' },
  { key: 'orderId', label: '订单 ID', type: 'number' },
  { key: 'afterSaleType', label: '类型', type: 'enum', options: [
    { value: 'refund', label: '退款' }, { value: 'return', label: '退货' },
    { value: 'exchange', label: '换货' }, { value: 'resend', label: '补发' },
  ] },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'amount', label: '金额', type: 'number' },
  { key: 'reason', label: '原因', type: 'text' },
  { key: 'customerNote', label: '客户备注', type: 'text' },
  { key: 'operatorNote', label: '处理备注', type: 'text' },
  { key: 'financeVoucherNo', label: '财务凭证号', type: 'text' },
  { key: 'wmsOutboundOrderId', label: 'WMS 出库单', type: 'number' },
  { key: 'createdByName', label: '创建人', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'approvedAt', label: '审批日期', type: 'date' },
  { key: 'completedAt', label: '完成日期', type: 'date' },
]

export const ORDER_RULE_FIELDS: FilterField[] = [
  { key: 'ruleName', label: '规则名称', type: 'text' },
  { key: 'ruleType', label: '规则类型', type: 'enum', options: [
    { value: 'merge', label: '合单' }, { value: 'split', label: '拆单' },
    { value: 'presale', label: '预售' }, { value: 'gift', label: '赠品' },
  ] },
  { key: 'shopId', label: '店铺 ID', type: 'number' },
  { key: 'channelId', label: '渠道 ID', type: 'number' },
  { key: 'priority', label: '优先级', type: 'number' },
  { key: 'isActive', label: '启用', type: 'enum', options: boolOptions },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'updatedAt', label: '更新日期', type: 'date' },
]

export const INVENTORY_RULE_FIELDS: FilterField[] = [
  { key: 'ruleName', label: '规则名称', type: 'text' },
  { key: 'ruleType', label: '规则类型', type: 'enum', options: [
    { value: 'allocate', label: '库存分配' }, { value: 'sync', label: '库存同步' },
  ] },
  { key: 'shopId', label: '店铺 ID', type: 'number' },
  { key: 'channelId', label: '渠道 ID', type: 'number' },
  { key: 'priority', label: '优先级', type: 'number' },
  { key: 'isActive', label: '启用', type: 'enum', options: boolOptions },
  { key: 'version', label: '版本', type: 'number' },
  { key: 'remark', label: '备注', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const INVENTORY_STOCK_FIELDS: FilterField[] = [
  { key: 'channelSkuCode', label: '渠道 SKU', type: 'text' },
  { key: 'plmProductId', label: 'PLM 商品 ID', type: 'number' },
  { key: 'warehouseCode', label: '仓库编码', type: 'text' },
  { key: 'availableQty', label: '可用库存', type: 'number' },
  { key: 'lockedQty', label: '锁定库存', type: 'number' },
  { key: 'updatedAt', label: '更新日期', type: 'date' },
]

export const INVENTORY_EVENT_FIELDS: FilterField[] = [
  { key: 'channelSkuCode', label: '渠道 SKU', type: 'text' },
  { key: 'shopId', label: '店铺 ID', type: 'number' },
  { key: 'quantity', label: '数量', type: 'number' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'retryCount', label: '重试次数', type: 'number' },
  { key: 'errorMessage', label: '错误信息', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const BLACKLIST_FIELDS: FilterField[] = [
  { key: 'matchType', label: '匹配类型', type: 'text' },
  { key: 'matchValue', label: '匹配值', type: 'text' },
  { key: 'reason', label: '原因', type: 'text' },
  { key: 'isActive', label: '启用', type: 'enum', options: boolOptions },
  { key: 'createdBy', label: '创建人', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'expiresAt', label: '过期日期', type: 'date' },
]

export const RISK_RULE_FIELDS: FilterField[] = [
  { key: 'ruleName', label: '规则名称', type: 'text' },
  { key: 'ruleType', label: '规则类型', type: 'text' },
  { key: 'action', label: '动作', type: 'text' },
  { key: 'shopId', label: '店铺 ID', type: 'number' },
  { key: 'priority', label: '优先级', type: 'number' },
  { key: 'isActive', label: '启用', type: 'enum', options: boolOptions },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const RISK_REVIEW_FIELDS: FilterField[] = [
  { key: 'orderId', label: '订单 ID', type: 'number' },
  { key: 'source', label: '来源', type: 'text' },
  { key: 'reason', label: '原因', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'operator', label: '复核人', type: 'text' },
  { key: 'operatorNote', label: '复核备注', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'reviewedAt', label: '复核日期', type: 'date' },
]
