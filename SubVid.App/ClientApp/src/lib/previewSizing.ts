export type PreviewDimensions = {
  width: number
  height: number
}

export type PreviewDimensionAxis = 'width' | 'height'

export const minimumPreviewDimension = 48
export const maximumPreviewDimension = 4096

export function resizePreviewDimensions(
  current: PreviewDimensions,
  sourceAspectRatio: number,
  axis: PreviewDimensionAxis,
  requestedValue: number,
): PreviewDimensions {
  if (!Number.isFinite(requestedValue) || requestedValue <= 0) return current

  const aspectRatio = Number.isFinite(sourceAspectRatio) && sourceAspectRatio > 0
    ? sourceAspectRatio
    : Math.max(minimumPreviewDimension, current.width)
      / Math.max(minimumPreviewDimension, current.height)

  if (axis === 'width') {
    const width = clampDimension(requestedValue)
    const height = width / aspectRatio
    if (height > maximumPreviewDimension) {
      return {
        width: maximumPreviewDimension * aspectRatio,
        height: maximumPreviewDimension,
      }
    }
    return {
      width,
      height,
    }
  }

  const height = clampDimension(requestedValue)
  const width = height * aspectRatio
  if (width > maximumPreviewDimension) {
    return {
      width: maximumPreviewDimension,
      height: maximumPreviewDimension / aspectRatio,
    }
  }
  return {
    width,
    height,
  }
}

function clampDimension(value: number) {
  return Math.min(maximumPreviewDimension, Math.max(minimumPreviewDimension, value))
}
