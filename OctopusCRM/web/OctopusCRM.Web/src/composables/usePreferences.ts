import { ref, watch } from 'vue'

export type ThemeMode = 'light' | 'dark'
export type DensityMode = 'default' | 'compact' | 'comfy'

const THEME_KEY = 'octopus:theme'
const DENSITY_KEY = 'octopus:density'

function readTheme(): ThemeMode {
  try { return localStorage.getItem(THEME_KEY) === 'dark' ? 'dark' : 'light' } catch { return 'light' }
}
function readDensity(): DensityMode {
  try {
    const v = localStorage.getItem(DENSITY_KEY)
    return v === 'compact' || v === 'comfy' ? v : 'default'
  } catch { return 'default' }
}

const theme = ref<ThemeMode>(readTheme())
const density = ref<DensityMode>(readDensity())

function apply() {
  document.documentElement.classList.toggle('dark', theme.value === 'dark')
  if (density.value === 'default') document.documentElement.removeAttribute('data-density')
  else document.documentElement.setAttribute('data-density', density.value)
}

watch([theme, density], () => {
  apply()
  try {
    localStorage.setItem(THEME_KEY, theme.value)
    localStorage.setItem(DENSITY_KEY, density.value)
  } catch { /* ignore */ }
}, { immediate: true })

export function usePreferences() {
  function toggleTheme() {
    theme.value = theme.value === 'dark' ? 'light' : 'dark'
    return theme.value
  }
  function toggleDensity() {
    density.value = density.value === 'default' ? 'compact'
      : density.value === 'compact' ? 'comfy' : 'default'
    return density.value
  }
  return { theme, density, toggleTheme, toggleDensity }
}
