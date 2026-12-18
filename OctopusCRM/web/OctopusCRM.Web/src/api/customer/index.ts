import type { ApiResponse, PagedResult, PageQuery } from '../types'
import type {
  CustomerListRow,
  CustomerDetail,
  CreateCustomerRequest,
  UpdateCustomerRequest,
  CreateContactRequest,
  CustomerQuery,
  DuplicateHint,
  FollowUpView,
  FollowUpRequest,
  FollowUpLogRow,
  FollowUpLogQuery,
  AccessLogView,
  ContactRow,
} from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/customer')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getCustomerList(
  params: CustomerQuery & PageQuery
): Promise<PagedResult<CustomerListRow>> {
  return unwrap(await http.get<ApiResponse<PagedResult<CustomerListRow>>>('', { params }))
}

export async function getCustomerById(id: number): Promise<CustomerDetail> {
  return unwrap(await http.get<ApiResponse<CustomerDetail>>(`/${id}`))
}

export async function createCustomer(data: CreateCustomerRequest): Promise<CustomerDetail> {
  return unwrap(await http.post<ApiResponse<CustomerDetail>>('', data))
}

export async function updateCustomer(data: UpdateCustomerRequest): Promise<CustomerDetail> {
  const { customerId, ...body } = data
  return unwrap(await http.put<ApiResponse<CustomerDetail>>(`/${customerId}`, body))
}

export async function deleteCustomer(id: number): Promise<void> {
  return unwrap(await http.delete<ApiResponse<void>>(`/${id}`))
}

export async function addContact(data: CreateContactRequest): Promise<void> {
  return unwrap(await http.post<ApiResponse<void>>('/contact', data))
}

/** 查重：只返回"已有主"提示，不含联系方式。 */
export async function checkDuplicate(params: { name?: string; phone?: string }): Promise<DuplicateHint[]> {
  return unwrap(await http.get<ApiResponse<DuplicateHint[]>>('/duplicate-check', { params }))
}

export async function claimCustomer(id: number): Promise<CustomerDetail> {
  return unwrap(await http.post<ApiResponse<CustomerDetail>>(`/${id}/claim`))
}

export async function releaseCustomer(id: number): Promise<void> {
  return unwrap(await http.post<ApiResponse<void>>(`/${id}/release`))
}

/** 查看明文联系方式，reason 必填且服务端留痕。 */
export async function revealContact(
  customerId: number,
  contactId: number,
  reason: string
): Promise<ContactRow> {
  return unwrap(await http.post<ApiResponse<ContactRow>>(`/${customerId}/contact/${contactId}/reveal`, { reason }))
}

export async function getFollowUps(id: number): Promise<FollowUpView[]> {
  return unwrap(await http.get<ApiResponse<FollowUpView[]>>(`/${id}/follow-ups`))
}

export async function addFollowUp(id: number, data: FollowUpRequest): Promise<FollowUpView> {
  return unwrap(await http.post<ApiResponse<FollowUpView>>(`/${id}/follow-ups`, data))
}

export async function getAccessLogs(id: number): Promise<AccessLogView[]> {
  return unwrap(await http.get<ApiResponse<AccessLogView[]>>(`/${id}/access-logs`))
}

/** 集团账号跟进日志（仅 admin / yiyi_admin 可读）。 */
export async function getFollowUpLog(params: FollowUpLogQuery): Promise<FollowUpLogRow[]> {
  return unwrap(await http.get<ApiResponse<FollowUpLogRow[]>>('/follow-up-log', { params }))
}
