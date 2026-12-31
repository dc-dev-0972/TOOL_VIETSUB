import { describe, expect, it } from 'vitest'
import { normalizeThemeMode, THEME_META_COLORS } from './theme'

describe('theme', () => {
  it('normalizes valid and fallback theme values', () => {
    expect(normalizeThemeMode('light')).toBe('light')
    expect(normalizeThemeMode('dark')).toBe('dark')
    expect(normalizeThemeMode(null)).toBe('dark')
    expect(normalizeThemeMode('system')).toBe('dark')
  })

  it('provides distinct neutral chrome meta colors for dark and light modes', () => {
    expect(THEME_META_COLORS.dark).toBe('#0e0e11')
    expect(THEME_META_COLORS.light).toBe('#f4f5f7')
  })
})
