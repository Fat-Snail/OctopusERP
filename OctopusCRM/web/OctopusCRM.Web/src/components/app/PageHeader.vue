<script setup lang="ts">
defineProps<{
  title?: string
  sub?: string
  systemBadge?: string
  summary?: string
  meta?: string
  noBorder?: boolean
}>()
</script>

<template>
  <div :class="['px-5 pt-4 pb-0 bg-card shrink-0', !noBorder && 'border-b border-border']">
    <div class="flex items-start justify-between gap-4 mb-3">
      <div class="min-w-0">
        <div class="flex items-center gap-2">
          <span
            v-if="systemBadge"
            class="font-mono text-[10px] font-semibold px-1.5 py-0.5 rounded-[var(--radius-sm)] bg-primary-soft text-primary-soft-fg"
          >{{ systemBadge }}</span>
          <h1 class="text-[18px] font-semibold tracking-[-0.01em] text-foreground leading-tight">
            {{ title }}
          </h1>
        </div>
        <p v-if="sub" class="text-[12px] text-muted-foreground mt-0.5">{{ sub }}</p>
        <p v-if="summary" class="text-[11.5px] text-muted-foreground mt-1">{{ summary }}</p>
      </div>
      <div class="flex items-center gap-2 shrink-0 pt-0.5">
        <slot name="actions" />
      </div>
    </div>
    <div v-if="meta || $slots.tabs" class="flex items-center justify-between gap-3 pb-2 text-[11px] text-muted-foreground font-mono-tnum">
      <span>{{ meta }}</span>
      <slot name="tabs" />
    </div>
  </div>
</template>
