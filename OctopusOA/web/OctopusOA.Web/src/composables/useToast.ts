import { ref } from 'vue'

export type ToastKind = 'info' | 'success' | 'error'

const message = ref('')
const kind = ref<ToastKind>('info')
let timer: ReturnType<typeof setTimeout> | null = null

export function useToast() {
  function toast(text: string, type: ToastKind = 'info') {
    message.value = text
    kind.value = type
    if (timer) clearTimeout(timer)
    timer = setTimeout(() => { message.value = '' }, 2600)
  }
  return { message, kind, toast }
}
