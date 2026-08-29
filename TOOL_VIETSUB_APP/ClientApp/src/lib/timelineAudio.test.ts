import { describe, expect, it } from 'vitest'
import { buildOriginalAudioClips } from './timelineAudio'

describe('buildOriginalAudioClips', () => {
  it('keeps original audio as one independent full-duration clip', () => {
    expect(buildOriginalAudioClips(419.491701, true)).toEqual([{
      key: 'source-audio',
      start: 0,
      end: 419.491701,
    }])
  })

  it('does not render an audio clip when the source has no audio', () => {
    expect(buildOriginalAudioClips(419.491701, false)).toEqual([])
  })
})
