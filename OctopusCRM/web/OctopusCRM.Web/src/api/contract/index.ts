import type { ApiResponse, PagedResult, PageQuery } from '../types'
import type { ContractListRow, ContractDetail, ContractQuery } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/contract')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getContractList(
  params: ContractQuery & PageQuery
): Promise<PagedResult<ContractListRow>> {
  return unwrap(await http.get<ApiResponse<PagedResult<ContractListRow>>>('', { params }))
}

export async function getContractById(id: number): Promise<ContractDetail> {
  return unwrap(await http.get<ApiResponse<ContractDetail>>(`/${id}`))
}

export interface ContractPlmItem {
  itemId: number
  plmProductId: number | null
  productName: string
  quantity: number
  unit: string | null
  unitPrice: number
  amount: number
  product: import('../plm-product/types').PlmProductSnapshot | null
  links: { system: string; type: string; id: string | null; label: string; url: string | null }[]
}

export interface ContractPlmResult {
  contractId: number
  contractCode: string
  title: string
  totalAmount: number
  items: ContractPlmItem[]
  plmAvailable: boolean
  links: { system: string; type: string; id: string | null; label: string; url: string | null }[]
}

export async function getContractPlmProducts(id: number): Promise<ContractPlmResult> {
  return unwrap(await http.get<ApiResponse<ContractPlmResult>>(`/${id}/plm-products`))
}

export async function submitContract(id: number): Promise<void> {
  return unwrap(await http.put<ApiResponse<void>>(`/${id}/submit`))
}

export async function shipContract(id: number): Promise<void> {
  return unwrap(await http.put<ApiResponse<void>>(`/${id}/ship`))
}

export async function completeContract(id: number): Promise<void> {
  return unwrap(await http.put<ApiResponse<void>>(`/${id}/complete`))
}
