import { describe, expect, it } from 'vitest'
import { getBackgroundMusicPreviewTime } from './backgroundMusic'

describe('getBackgroundMusicPreviewTime', () => {
  it('stays silent before the selected video start', () => {
    expect(getBackgroundMusicPreviewTime(4.9, 30, 5, 0, true)).toBeNull()
  })

  it('applies the source trim offset', () => {
    expect(getBackgroundMusicPreviewTime(8, 30, 5, 4, false)).toBeCloseTo(7)
  })

  it('stops a non-looping track at its natural end', () => {
    expect(getBackgroundMusicPreviewTime(31, 30, 5, 4, false)).toBeNull()
  })

  it('loops only the playable portion after trim', () => {
    expect(getBackgroundMusicPreviewTime(32, 30, 5, 4, true)).toBeCloseTo(5)
  })

  it('clamps an out-of-range trim without returning an invalid time', () => {
    expect(getBackgroundMusicPreviewTime(0, 10, 0, 20, true)).toBeCloseTo(9.999)
  })
})
