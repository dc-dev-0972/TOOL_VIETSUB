import type { OcrRegion, VideoTransformSettings } from '../types'

export const defaultOcrRegion: OcrRegion = {
  x: 0,
  y: 0.6,
  width: 1,
  height: 0.4,
}

export const minimumOcrRegionWidth = 0.05
export const minimumOcrRegionHeight = 0.04

export function isValidOcrRegion(region: OcrRegion | null | undefined): region is OcrRegion {
  return Boolean(region)
    && Number.isFinite(region?.x)
    && Number.isFinite(region?.y)
    && Number.isFinite(region?.width)
    && Number.isFinite(region?.height)
    && region!.x >= 0
    && region!.y >= 0
    && region!.width >= minimumOcrRegionWidth
    && region!.height >= minimumOcrRegionHeight
    && region!.x + region!.width <= 1.000001
    && region!.y + region!.height <= 1.000001
}

export function normalizeOcrRegion(region: OcrRegion | null | undefined): OcrRegion {
  return isValidOcrRegion(region) ? { ...region } : { ...defaultOcrRegion }
}

export function mirrorOcrRegion(
  region: OcrRegion,
  transform: VideoTransformSettings,
): OcrRegion {
  return {
    ...region,
    x: transform.flipHorizontal ? 1 - region.x - region.width : region.x,
    y: transform.flipVertical ? 1 - region.y - region.height : region.y,
  }
}

export function moveOcrRegion(
  region: OcrRegion,
  deltaX: number,
  deltaY: number,
): OcrRegion {
  return {
    ...region,
    x: Math.min(1 - region.width, Math.max(0, region.x + deltaX)),
    y: Math.min(1 - region.height, Math.max(0, region.y + deltaY)),
  }
}

export type OcrResizeHandle = 'n' | 's' | 'e' | 'w' | 'nw' | 'ne' | 'sw' | 'se'

export function resizeOcrRegion(
  region: OcrRegion,
  handle: OcrResizeHandle,
  deltaX: number,
  deltaY: number,
): OcrRegion {
  const right = region.x + region.width
  const bottom = region.y + region.height
  const movesLeft = handle.includes('w')
  const movesRight = handle.includes('e')
  const movesTop = handle.includes('n')
  const movesBottom = handle.includes('s')
  const x = movesLeft
    ? Math.min(right - minimumOcrRegionWidth, Math.max(0, region.x + deltaX))
    : region.x
  const y = movesTop
    ? Math.min(bottom - minimumOcrRegionHeight, Math.max(0, region.y + deltaY))
    : region.y

  return {
    x,
    y,
    width: movesLeft
      ? right - x
      : movesRight
        ? Math.min(1 - region.x, Math.max(minimumOcrRegionWidth, region.width + deltaX))
        : region.width,
    height: movesTop
      ? bottom - y
      : movesBottom
        ? Math.min(1 - region.y, Math.max(minimumOcrRegionHeight, region.height + deltaY))
        : region.height,
  }
}
