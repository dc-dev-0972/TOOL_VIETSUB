import { describe, expect, it } from 'vitest'
import {
  maximumPreviewDimension,
  minimumPreviewDimension,
  resizePreviewDimensions,
} from './previewSizing'

describe('resizePreviewDimensions', () => {
  it('updates width and preserves the source aspect ratio', () => {
    expect(resizePreviewDimensions({ width: 180, height: 320 }, 9 / 16, 'width', 270))
      .toEqual({ width: 270, height: 480 })
  })

  it('updates height and preserves the source aspect ratio', () => {
    expect(resizePreviewDimensions({ width: 180, height: 320 }, 9 / 16, 'height', 640))
      .toEqual({ width: 360, height: 640 })
  })

  it('keeps invalid input from replacing the current size', () => {
    const current = { width: 180, height: 320 }
    expect(resizePreviewDimensions(current, 9 / 16, 'width', Number.NaN)).toBe(current)
    expect(resizePreviewDimensions(current, 9 / 16, 'height', 0)).toBe(current)
  })

  it('limits very small and very large dimensions', () => {
    expect(resizePreviewDimensions({ width: 100, height: 100 }, 1, 'width', 1))
      .toEqual({ width: minimumPreviewDimension, height: minimumPreviewDimension })
    expect(resizePreviewDimensions({ width: 100, height: 100 }, 1, 'height', 99999))
      .toEqual({ width: maximumPreviewDimension, height: maximumPreviewDimension })
  })
})
