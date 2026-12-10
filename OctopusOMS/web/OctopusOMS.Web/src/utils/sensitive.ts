/** 前端展示层脱敏：仅遮蔽渲染结果，不修改原始数据、不替代后端边界。 */
export const SENSITIVE_MASK = '****'

/** 电话/手机号：保留前 3 后 4，其余遮蔽。 */
export function maskPhone(value: string | null | undefined, canView: boolean): string {
  const text = value?.trim() ?? ''
  if (!text) return '—'
  if (canView) return text
  return text.length <= 7 ? SENSITIVE_MASK : `${text.slice(0, 3)}${SENSITIVE_MASK}${text.slice(-4)}`
}

/** 通用敏感文本：无权限时整段遮蔽（客户名、黑名单匹配值、金额等）。 */
export function maskText(value: string | null | undefined, canView: boolean): string {
  const text = value?.trim() ?? ''
  if (!text) return '—'
  return canView ? text : SENSITIVE_MASK
}
