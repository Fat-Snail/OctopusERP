<script setup lang="ts">
import { ExternalLink, Link2 } from '@lucide/vue'

export interface RelatedLink {
  system: string
  type: string
  id: string | null
  label: string
  url: string | null
}

defineProps<{
  links: RelatedLink[]
  title?: string
}>()
</script>

<template>
  <div v-if="links.length" class="flex flex-wrap items-center gap-1.5">
    <span class="inline-flex items-center gap-1 text-[11px] text-muted-foreground mr-1">
      <Link2 :size="12" /> {{ title || '关联单据' }}
    </span>
    <a
      v-for="(link, i) in links"
      :key="i"
      :href="link.url || undefined"
      :target="link.url ? '_blank' : undefined"
      :rel="link.url ? 'noopener noreferrer' : undefined"
      class="inline-flex items-center gap-1 px-2 py-0.5 rounded-md border border-border bg-subtle text-[11px] text-foreground hover:text-primary transition-colors"
      :class="link.url ? 'cursor-pointer' : 'cursor-default'"
    >
      <span class="text-[10px] text-muted-foreground">{{ link.system }}</span>
      {{ link.label }}
      <ExternalLink v-if="link.url" :size="11" />
    </a>
  </div>
</template>
