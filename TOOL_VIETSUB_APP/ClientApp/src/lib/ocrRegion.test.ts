import { describe, expect, it } from 'vitest'
import {
  defaultOcrRegion,
  mirrorOcrRegion,
  moveOcrRegion,
  normalizeOcrRegion,
  resizeOcrRegion,
} from './ocrRegion'

describe('ocrRegion', () => {
  it('falls back to the legacy bottom crop for invalid values', () => {
    expect(normalizeOcrRegion({ x: -1, y: 0, width: 2, height: 1 }))
      .toEqual(defaultOcrRegion)
  })

  it('mirrors source coordinates for a flipped preview and back', () => {
    const source = { x: 0.1, y: 0.7, width: 0.6, height: 0.2 }
    const transform = { flipHorizontal: true, flipVertical: true }
    const displayed = mirrorOcrRegion(source, transform)
    expect(displayed.x).toBeCloseTo(0.3)
    expect(displayed.y).toBeCloseTo(0.1)
    const restored = mirrorOcrRegion(displayed, transform)
    expect(restored.x).toBeCloseTo(source.x)
    expect(restored.y).toBeCloseTo(source.y)
    expect(restored.width).toBeCloseTo(source.width)
    expect(restored.height).toBeCloseTo(source.height)
  })

  it('keeps moved and resized regions inside the video', () => {
    const source = { x: 0.2, y: 0.7, width: 0.6, height: 0.2 }
    expect(moveOcrRegion(source, 1, 1)).toEqual({ x: 0.4, y: 0.8, width: 0.6, height: 0.2 })
    const resized = resizeOcrRegion(source, 'se', 1, 1)
    expect(resized.x).toBeCloseTo(0.2)
    expect(resized.y).toBeCloseTo(0.7)
    expect(resized.width).toBeCloseTo(0.8)
    expect(resized.height).toBeCloseTo(0.3)
  })
})
