export type TimelineAudioClip = {
  key: string
  start: number
  end: number
}

export function buildOriginalAudioClips(
  duration: number,
  sourceAudioAvailable: boolean,
): TimelineAudioClip[] {
  if (!sourceAudioAvailable || !Number.isFinite(duration) || duration <= 0) return []

  return [{
    key: 'source-audio',
    start: 0,
    end: duration,
  }]
}
