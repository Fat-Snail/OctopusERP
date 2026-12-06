<script setup lang="ts">
defineProps<{
  display?: string | null
  name?: string | null
  dept?: string | null
}>()
</script>

<template>
  <span v-if="display" class="text-foreground">{{ display }}</span>
  <span v-else-if="name" class="text-foreground">
    {{ name }}<span v-if="dept" class="text-muted-foreground">（{{ dept }}）</span>
  </span>
  <span v-else class="text-muted-foreground" title="UMC 不可达或该用户已不存在">未知用户</span>
</template>
