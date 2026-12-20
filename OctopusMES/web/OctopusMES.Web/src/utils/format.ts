/** YE-34 页面共用格式化工具（时间/金额/数量/比率/错误信息）。 */

export function fmtTime(v?: string | null): string {
  if (!v) return '—'
  return v.replace('T', ' ').slice(0, 16)
}

export function fmtDate(v?: string | null): string {
  if (!v) return '—'
  return v.replace('T', ' ').slice(0, 10)
}

export function fmtMoney(v?: number | null): string {
  if (v == null) return '—'
  return `¥${Number(v).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`
}

export function fmtQty(v?: number | null): string {
  if (v == null) return '—'
  const n = Number(v)
  return Number.isInteger(n) ? String(n) : n.toFixed(2)
}

export function fmtPrice(v?: number | null): string {
  if (v == null) return '—'
  return `¥${Number(v).toFixed(2)}`
}

export function fmtPct(v?: number | null): string {
  if (v == null) return '—'
  return `${(Number(v) * 100).toFixed(1)}%`
}

export function messageOf(e: unknown): string {
  return e instanceof Error ? e.message : '请求失败，请稍后重试'
}
