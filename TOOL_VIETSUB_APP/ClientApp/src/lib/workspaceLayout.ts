export type WorkspaceGridLayoutOptions = {
  settingsDetached: boolean
  previewDetached: boolean
  subtitlesDetached: boolean
  settingsWidth: number
  subtitlesWidth: number
  minimumSettingsWidth: number
  minimumPreviewWidth: number
  minimumSubtitlesWidth: number
  resizerSize: number
}

export type WorkspaceGridLayout = {
  gridTemplateColumns: string
  settingsSeparatorVisible: boolean
  subtitlesSeparatorVisible: boolean
}

export function getWorkspaceGridLayout({
  settingsDetached,
  previewDetached,
  subtitlesDetached,
  settingsWidth,
  subtitlesWidth,
  minimumSettingsWidth,
  minimumPreviewWidth,
  minimumSubtitlesWidth,
  resizerSize,
}: WorkspaceGridLayoutOptions): WorkspaceGridLayout {
  const settingsSeparatorVisible = !settingsDetached
    && (!previewDetached || !subtitlesDetached)
  const subtitlesSeparatorVisible = !previewDetached && !subtitlesDetached
  const settingsColumn = settingsDetached
    ? '0px'
    : previewDetached ? `minmax(${minimumSettingsWidth}px, 1fr)` : `${settingsWidth}px`
  const previewColumn = previewDetached
    ? '0px'
    : `minmax(${minimumPreviewWidth}px, 1fr)`
  const subtitlesColumn = subtitlesDetached
    ? '0px'
    : previewDetached ? `minmax(${minimumSubtitlesWidth}px, 1fr)` : `${subtitlesWidth}px`

  return {
    settingsSeparatorVisible,
    subtitlesSeparatorVisible,
    gridTemplateColumns: [
      settingsColumn,
      settingsSeparatorVisible ? `${resizerSize}px` : '0px',
      previewColumn,
      subtitlesSeparatorVisible ? `${resizerSize}px` : '0px',
      subtitlesColumn,
    ].join(' '),
  }
}
