import { describe, expect, it } from 'vitest'
import { getWorkspaceGridLayout } from './workspaceLayout'

const defaults = {
  settingsWidth: 315,
  subtitlesWidth: 340,
  minimumSettingsWidth: 250,
  minimumPreviewWidth: 400,
  minimumSubtitlesWidth: 280,
  resizerSize: 10,
}

describe('workspace grid layout', () => {
  it.each([
    {
      name: 'keeps all docked panels in their five fixed tracks',
      detached: [false, false, false],
      columns: '315px 10px minmax(400px, 1fr) 10px 340px',
      separators: [true, true],
    },
    {
      name: 'expands preview when settings is detached',
      detached: [true, false, false],
      columns: '0px 0px minmax(400px, 1fr) 10px 340px',
      separators: [false, true],
    },
    {
      name: 'splits the workspace when preview is detached',
      detached: [false, true, false],
      columns: 'minmax(250px, 1fr) 10px 0px 0px minmax(280px, 1fr)',
      separators: [true, false],
    },
    {
      name: 'expands preview when subtitles is detached',
      detached: [false, false, true],
      columns: '315px 10px minmax(400px, 1fr) 0px 0px',
      separators: [true, false],
    },
    {
      name: 'keeps only subtitles when settings and preview are detached',
      detached: [true, true, false],
      columns: '0px 0px 0px 0px minmax(280px, 1fr)',
      separators: [false, false],
    },
    {
      name: 'keeps preview visible when both side panels are detached',
      detached: [true, false, true],
      columns: '0px 0px minmax(400px, 1fr) 0px 0px',
      separators: [false, false],
    },
    {
      name: 'keeps only settings when preview and subtitles are detached',
      detached: [false, true, true],
      columns: 'minmax(250px, 1fr) 0px 0px 0px 0px',
      separators: [false, false],
    },
    {
      name: 'collapses all workspace tracks when every panel is detached',
      detached: [true, true, true],
      columns: '0px 0px 0px 0px 0px',
      separators: [false, false],
    },
  ])('$name', ({ detached, columns, separators }) => {
    const [settingsDetached, previewDetached, subtitlesDetached] = detached
    const layout = getWorkspaceGridLayout({
      ...defaults,
      settingsDetached,
      previewDetached,
      subtitlesDetached,
    })

    expect(layout.gridTemplateColumns).toBe(columns)
    expect([
      layout.settingsSeparatorVisible,
      layout.subtitlesSeparatorVisible,
    ]).toEqual(separators)
  })
})
