import type { FilterField } from '@/lib/filterRules'

export const EMPLOYEE_FIELDS: FilterField[] = [
  { key: 'employeeNo', label: '工号', type: 'text' },
  { key: 'fullName', label: '姓名', type: 'text' },
  { key: 'department', label: '部门', type: 'text' },
  { key: 'position', label: '岗位', type: 'text' },
  { key: 'employmentType', label: '用工类型', type: 'enum', options: [
    { value: 'full_time', label: '全职' }, { value: 'part_time', label: '兼职' },
    { value: 'intern', label: '实习' }, { value: 'contract', label: '劳务' },
  ] },
  { key: 'status', label: '状态', type: 'enum', options: [
    { value: 'active', label: '在职' }, { value: 'probation', label: '试用期' },
    { value: 'resigned', label: '离职' },
  ] },
  { key: 'baseSalary', label: '基本薪资', type: 'number' },
  { key: 'phone', label: '手机号', type: 'text' },
  { key: 'email', label: '邮箱', type: 'text' },
  { key: 'hiredAt', label: '入职日期', type: 'date' },
  { key: 'regularizedAt', label: '转正日期', type: 'date' },
  { key: 'resignedAt', label: '离职日期', type: 'date' },
]

export const PAYROLL_FIELDS: FilterField[] = [
  { key: 'periodCode', label: '期间编码', type: 'text' },
  { key: 'year', label: '年份', type: 'number' },
  { key: 'month', label: '月份', type: 'number' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'employeeCount', label: '人数', type: 'number' },
  { key: 'totalGrossPay', label: '应发合计', type: 'number' },
  { key: 'totalNetPay', label: '实发合计', type: 'number' },
  { key: 'finVoucherId', label: '财务凭证 ID', type: 'number' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'paidAt', label: '发薪日期', type: 'date' },
]

export const LEAVE_FIELDS: FilterField[] = [
  { key: 'leaveType', label: '假期类型', type: 'enum', options: [
    { value: 'annual', label: '年假' }, { value: 'sick', label: '病假' },
    { value: 'personal', label: '事假' }, { value: 'marriage', label: '婚假' },
    { value: 'maternity', label: '产假' },
  ] },
  { key: 'year', label: '年度', type: 'number' },
  { key: 'totalDays', label: '总额(天)', type: 'number' },
  { key: 'usedDays', label: '已用', type: 'number' },
  { key: 'remainingDays', label: '剩余', type: 'number' },
]

export const KPI_FIELDS: FilterField[] = [
  { key: 'period', label: '考核周期', type: 'text' },
  { key: 'title', label: '标题', type: 'text' },
  { key: 'score', label: '分数', type: 'number' },
  { key: 'grade', label: '等级', type: 'text' },
  { key: 'comment', label: '评语', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]
