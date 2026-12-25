<script setup lang="ts">
import { ref, onMounted, onUnmounted } from 'vue'
import { useRouter } from 'vue-router'
import Icon from '@/components/Icon.vue'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useToast } from '@/composables/useToast'

const router = useRouter()
const { tabs, activePath, dirtyPaths, remove, removeOthers, removeRight, removeAll } = useWorkspaceTabs()
const { toast } = useToast()

const menuOpen = ref(false)
const contextMenu = ref<{ x: number; y: number; path: string } | null>(null)

function open(path: string) {
  if (path !== activePath.value) router.push(path)
  menuOpen.value = false
}

function close(path: string) {
  const wasActive = activePath.value === path
  const next = remove(path)
  if (wasActive && next) router.push(next)
}

function closeOthers(path: string) {
  removeOthers(path)
  if (activePath.value !== path) router.push(path)
  menuOpen.value = false
  contextMenu.value = null
  toast('已关闭其他页签')
}

function closeRight(path: string) {
  removeRight(path)
  menuOpen.value = false
  contextMenu.value = null
  toast('已关闭右侧页签')
}

function closeAll() {
  removeAll()
  router.push('/workspaces')
  menuOpen.value = false
  contextMenu.value = null
  toast('已关闭全部非固定页签')
}

function onContext(e: MouseEvent, path: string) {
  e.preventDefault()
  contextMenu.value = { x: e.clientX, y: Math.min(e.clientY, window.innerHeight - 140), path }
}

function onDocClick(e: MouseEvent) {
  const target = e.target as Element
  if (!target.closest('[data-tabs-menu]')) menuOpen.value = false
  if (!target.closest('[data-tabs-context]')) contextMenu.value = null
}

onMounted(() => document.addEventListener('click', onDocClick))
onUnmounted(() => document.removeEventListener('click', onDocClick))
</script>

<template>
  <div class="h-9 shrink-0 bg-card border-b border-border flex items-center px-2 gap-1">
    <div class="flex-1 min-w-0 flex items-center gap-1 overflow-x-auto scrollbar-thin">
      <button
        v-for="tab in tabs"
        :key="tab.path"
        :class="[
          'group h-7 shrink-0 flex items-center gap-1.5 px-2.5 rounded-[var(--radius)] text-[11.5px] border transition-colors cursor-pointer',
          tab.path === activePath
            ? 'bg-primary-soft text-primary-soft-fg border-primary/30 font-medium'
            : 'bg-transparent text-muted-foreground border-transparent hover:bg-muted hover:text-foreground'
        ]"
        :title="tab.path"
        @click="open(tab.path)"
        @contextmenu="onContext($event, tab.path)"
      >
        <Icon name="layout-dashboard" v-if="tab.path === '/home'" :size="12" class="shrink-0" />
        <span class="truncate max-w-[140px]">{{ tab.title }}</span>
        <span v-if="dirtyPaths[tab.path]" class="w-1.5 h-1.5 rounded-full bg-warning shrink-0" title="含自定义筛选条件" />
        <span
          v-if="tab.closable"
          role="button"
          :title="'关闭 ' + tab.title"
          class="w-4 h-4 -mr-1 flex items-center justify-center rounded hover:bg-foreground/10 opacity-60 group-hover:opacity-100"
          @click.stop="close(tab.path)"
        >
          <Icon name="x" :size="11" />
        </span>
      </button>
    </div>

    <!-- Batch tab actions -->
    <div class="relative shrink-0" data-tabs-menu>
      <button
        class="h-7 px-2 flex items-center gap-1 rounded-[var(--radius)] text-[11px] text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent"
        title="页签操作"
        @click.stop="menuOpen = !menuOpen"
      >
        页签 <Icon name="chevron-down" :size="11" />
      </button>
      <div
        v-if="menuOpen"
        class="absolute right-0 top-full mt-1 z-40 w-[132px] bg-card border border-border rounded-[var(--radius-lg)] shadow-lg py-1 text-[11.5px]"
        @click.stop
      >
        <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="closeOthers(activePath)">关闭其他</button>
        <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="closeRight(activePath)">关闭右侧</button>
        <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="closeAll">关闭全部</button>
      </div>
    </div>

    <!-- Right-click tab menu -->
    <div
      v-if="contextMenu"
      data-tabs-context
      class="fixed z-50 w-[132px] bg-card border border-border rounded-[var(--radius-lg)] shadow-lg py-1 text-[11.5px]"
      :style="{ left: contextMenu.x + 'px', top: contextMenu.y + 'px' }"
      @click.stop
    >
      <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="close(contextMenu.path)">关闭页签</button>
      <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="closeOthers(contextMenu.path)">关闭其他</button>
      <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="closeRight(contextMenu.path)">关闭右侧</button>
      <button class="w-full text-left px-3 py-1.5 hover:bg-muted cursor-pointer border-0 bg-transparent text-foreground" @click="closeAll">关闭全部</button>
    </div>
  </div>
</template>
