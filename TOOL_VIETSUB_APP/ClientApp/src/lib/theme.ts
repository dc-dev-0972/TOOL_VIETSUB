import { hasNativeHost, postToHost } from './host'

export type ThemeMode = 'dark' | 'light'

export const THEME_STORAGE_KEY = 'tool-vietsub:theme:v1'
export const THEME_SYNC_CHANNEL_NAME = 'tool-vietsub:theme-sync:v1'

export const THEME_META_COLORS: Record<ThemeMode, string> = {
  dark: '#0e0e11',
  light: '#f4f5f7',
}

export function normalizeThemeMode(value: unknown): ThemeMode {
  return value === 'light' ? 'light' : 'dark'
}

export function readSavedTheme(): ThemeMode {
  try {
    const queryTheme = new URLSearchParams(window.location.search).get('theme')
    if (queryTheme === 'light' || queryTheme === 'dark') {
      return queryTheme
    }
    return normalizeThemeMode(window.localStorage.getItem(THEME_STORAGE_KEY))
  } catch {
    return 'dark'
  }
}

export function persistTheme(theme: ThemeMode): void {
  try {
    window.localStorage.setItem(THEME_STORAGE_KEY, theme)
  } catch {
    // Theme switching still works in-memory if localStorage is unavailable.
  }
}

export function applyThemeToDocument(theme: ThemeMode): void {
  if (typeof document === 'undefined') return
  const root = document.documentElement
  root.dataset.theme = theme
  root.classList.toggle('dark', theme === 'dark')
  root.classList.toggle('light', theme === 'light')
  root.style.colorScheme = theme

  const meta = document.querySelector('meta[name="theme-color"]')
  if (meta) {
    meta.setAttribute('content', THEME_META_COLORS[theme])
  }
}

export function notifyHostTheme(theme: ThemeMode): void {
  if (hasNativeHost()) {
    postToHost('window:theme', { theme })
  }
}

export function broadcastTheme(theme: ThemeMode): void {
  if (typeof window === 'undefined' || !('BroadcastChannel' in window)) return
  try {
    const channel = new BroadcastChannel(THEME_SYNC_CHANNEL_NAME)
    channel.postMessage({ type: 'theme:changed', theme })
    channel.close()
  } catch {
    // Ignore BroadcastChannel errors in restricted environments.
  }
}

export function subscribeThemeSync(onTheme: (theme: ThemeMode) => void): () => void {
  if (typeof window === 'undefined') return () => {}

  const handleStorage = (event: StorageEvent) => {
    if (event.key !== THEME_STORAGE_KEY) return
    onTheme(normalizeThemeMode(event.newValue))
  }
  window.addEventListener('storage', handleStorage)

  let channel: BroadcastChannel | null = null
  if ('BroadcastChannel' in window) {
    try {
      channel = new BroadcastChannel(THEME_SYNC_CHANNEL_NAME)
      channel.onmessage = (event: MessageEvent<{ type?: string, theme?: unknown }>) => {
        if (event.data?.type === 'theme:changed') {
          onTheme(normalizeThemeMode(event.data.theme))
        }
      }
    } catch {
      channel = null
    }
  }

  return () => {
    window.removeEventListener('storage', handleStorage)
    channel?.close()
  }
}
