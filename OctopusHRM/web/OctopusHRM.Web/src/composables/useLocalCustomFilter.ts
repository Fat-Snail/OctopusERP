import { computed, type Ref } from 'vue'
import { evaluateRules, type FilterField, type FilterGroup } from '@/lib/filterRules'
import { useCustomFilter } from '@/composables/useCustomFilter'

/**
 * 全量加载列表的自定义筛选：用规则引擎在本地对已取回的行求值，
 * 视图条、chips、抽屉、全量预览与分页列表共用同一套体验。
 */
export function useLocalCustomFilter<T extends object>(options: {
  rows: Readonly<Ref<T[]>>
  fields: FilterField[]
  pageKey: string
  tabPath?: string
}) {
  const filter = useCustomFilter({
    pageKey: options.pageKey,
    tabPath: options.tabPath,
    onChanged: () => {},
  })

  const asRow = (r: T) => r as unknown as Record<string, unknown>
  const filteredRows = computed(() =>
    options.rows.value.filter(r => evaluateRules(asRow(r), filter.group.value, options.fields))
  )

  async function countMatches(group: FilterGroup): Promise<number> {
    return options.rows.value.filter(r => evaluateRules(asRow(r), group, options.fields)).length
  }

  return { ...filter, filteredRows, countMatches }
}
