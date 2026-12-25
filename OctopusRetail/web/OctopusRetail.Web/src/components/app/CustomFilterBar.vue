<script setup lang="ts">
import Icon from '@/components/Icon.vue'
import CustomFilterDrawer from '@/components/app/CustomFilterDrawer.vue'
import { describeRule, type FilterField, type FilterGroup } from '@/lib/filterRules'
import type { CustomFilterState } from '@/composables/useCustomFilter'

const props = defineProps<{
  filter: CustomFilterState
  fields: FilterField[]
  /** 全量匹配数统计（用于抽屉实时预览）；不传则退回本页统计 */
  countMatches?: (group: FilterGroup) => Promise<number>
}>()
</script>

<template>
  <div class="space-y-2">
    <!-- Saved views bar -->
    <div class="flex items-center gap-1.5 flex-wrap">
      <button
        :class="['h-7 px-2.5 rounded-[var(--radius)] border text-[11.5px] cursor-pointer', filter.activeViewId.value === 'all' ? 'bg-primary-soft border-primary/30 text-primary-soft-fg font-medium' : 'bg-card border-border text-muted-foreground hover:text-foreground']"
        @click="filter.apply({ logic: 'AND', rules: [] }, 'all')"
      >默认全部</button>
      <button
        v-for="v in filter.views.value"
        :key="v.id"
        :class="['h-7 px-2.5 rounded-[var(--radius)] border text-[11.5px] cursor-pointer', filter.activeViewId.value === v.id ? 'bg-primary-soft border-primary/30 text-primary-soft-fg font-medium' : 'bg-card border-border text-muted-foreground hover:text-foreground']"
        @click="filter.selectView(v)"
      >{{ v.name }}</button>
      <button class="h-7 px-2 text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="filter.drawerOpen.value = true">+ 管理自定义视图</button>

      <div class="flex-1" />

      <button
        class="h-7 px-3 rounded-[var(--radius)] border border-input text-[11.5px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1.5"
        :class="filter.activeRules.value.length ? 'border-primary text-primary-soft-fg bg-primary-soft' : ''"
        @click="filter.drawerOpen.value = true"
      >
        <Icon name="sliders" :size="13" />自定义筛选
        <span v-if="filter.activeRules.value.length" class="px-1.5 rounded-full bg-primary text-primary-foreground text-[10px] font-mono-tnum">{{ filter.activeRules.value.length }}</span>
      </button>
    </div>

    <!-- Active custom filter chips -->
    <div v-if="filter.activeRules.value.length" class="flex items-center gap-1.5 flex-wrap px-1 text-[11px]">
      <span class="text-muted-foreground">{{ filter.group.value.logic === 'OR' ? '满足任一' : '满足全部' }}</span>
      <span
        v-for="rule in filter.activeRules.value"
        :key="rule.id"
        class="inline-flex items-center gap-1 h-6 pl-2 pr-1 rounded-[var(--radius)] border border-primary/30 bg-primary-soft text-primary-soft-fg"
      >
        {{ describeRule(rule, props.fields) }}
        <button class="w-4 h-4 flex items-center justify-center rounded hover:bg-foreground/10 cursor-pointer border-0 bg-transparent p-0" title="移除条件" @click="filter.removeRule(rule.id)">
          <Icon name="x" :size="10" />
        </button>
      </span>
      <button class="text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="filter.drawerOpen.value = true">编辑条件</button>
      <button class="text-muted-foreground hover:text-foreground cursor-pointer border-0 bg-transparent" @click="filter.reset()">清除筛选</button>
    </div>

    <CustomFilterDrawer
      v-model:open="filter.drawerOpen.value"
      :fields="props.fields"
      :page-key="filter.pageKey"
      :group="filter.group.value"
      :store="filter.store"
      :count-matches="props.countMatches"
      @apply="(g: FilterGroup) => filter.apply(g)"
      @views-changed="filter.refreshViews()"
    />
  </div>
</template>
