import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Header } from './Header'
import { PreviewPanel } from './PreviewPanel'
import { SettingsPanel } from './SettingsPanel'
import { SubtitlePanel } from './SubtitlePanel'
import { Timeline } from './Timeline'
import { demoSegments } from '../data/mock'
import type {
  AccountInfo,
  SubtitleRemovalSettings,
  SubtitleStyleSettings,
  TranslationSettingsInfo,
  VideoInfo,
  VideoTransformSettings,
} from '../types'

const sampleVideo: VideoInfo = {
  fileName: 'Vlog_Am_Thuc_Thai_Lan.mp4',
  extension: 'MP4',
  sizeBytes: 42_000_000,
  durationSeconds: 229.9,
  width: 1920,
  height: 1080,
  framesPerSecond: 30,
  hasAudio: true,
  playbackUrl: 'https://media.vietsub.local/video/sample.mp4',
}

const sampleAccount: AccountInfo = {
  userId: 'user-1',
  displayName: 'Studio User',
  email: 'studio@example.com',
  role: 'USER',
  status: 'ACTIVE',
  emailConfirmed: true,
  createdAtUtc: '2026-01-01T00:00:00Z',
  lastLoginAtUtc: null,
}

const sampleTranslation: TranslationSettingsInfo = {
  provider: 'gemini',
  qualityMode: 'balanced',
  modelId: 'gemini-3.6-flash',
  reviewEnabled: true,
  fallbackToLocal: true,
  projectContext: '',
  characterInstructions: '',
  styleInstructions: '',
  glossaryText: '',
  translationMemoryCount: 0,
}

const sampleRemoval: SubtitleRemovalSettings = {
  enabled: true,
  mode: 'blur',
  x: 0.05,
  y: 0.78,
  width: 0.9,
  height: 0.14,
  regions: [{ id: 'primary', x: 0.05, y: 0.78, width: 0.9, height: 0.14 }],
}

const sampleStyle: SubtitleStyleSettings = {
  presetId: 'readable',
  fontFamily: 'Arial',
  fontSizePercent: 4.5,
  bold: true,
  textColor: '#FFFFFF',
  outlineColor: '#000000',
  outlineSize: 2,
  shadowSize: 1,
  backgroundMode: 'none',
  backgroundColor: '#000000',
  backgroundOpacity: 60,
  horizontalAlignment: 'center',
  verticalPosition: 'bottom',
  positionXPercent: 50,
  positionYPercent: 92,
  maxWidthPercent: 86,
  maxLines: 2,
}

const sampleTransform: VideoTransformSettings = {
  flipHorizontal: false,
  flipVertical: false,
}

describe('Editor 4-zone UI redesign', () => {
  it('renders Header with concise video switcher and no duplicate settings gear icon', () => {
    const html = renderToStaticMarkup(
      <Header
        video={sampleVideo}
        maximized={false}
        activeNav="subtitle"
        theme="dark"
        onToggleTheme={vi.fn()}
        account={sampleAccount}
        currentProject={null}
        onNavChange={vi.fn()}
        onOpenProjects={vi.fn()}
        onCreateProject={vi.fn()}
        onOpenVideo={vi.fn()}
        onExportVideo={vi.fn()}
        onNotify={vi.fn()}
      />,
    )

    expect(html).toContain('Đổi video')
    expect(html).toContain('Xuất video')
    expect(html).toContain('ui-theme-morph is-dark')
    expect(html).toContain('ui-win-icon--maximize is-normal')
    expect(html).not.toContain('Tài khoản &amp; Cài đặt')
    expect(html).not.toContain('Giọng nói')
  })

  it('renders SettingsPanel with flat OCR inspector, collapsed secondary accordions, and single OCR CTA', () => {
    const html = renderToStaticMarkup(
      <SettingsPanel
        sourceLanguageCode="auto"
        ocrLanguageCode="auto"
        ocrRegion={{ x: 0.1, y: 0.78, width: 0.8, height: 0.14 }}
        ocrProcessingProfile="BALANCED"
        translationSettings={sampleTranslation}
        subtitleCount={demoSegments.length}
        subtitleSpeakers={[]}
        subtitleRemoval={sampleRemoval}
        subtitleStyle={sampleStyle}
        voiceSettings={null}
        canPrepareAudio={false}
        canRunOcr
        audioJob={null}
        transcriptionJob={null}
        ocrJob={null}
        pipelineJob={null}
        modelDownloadPercent={null}
        jobBusy={false}
        onLanguageSettingsChange={vi.fn()}
        onTranslationSettingsChange={vi.fn()}
        onSubtitleRemovalChange={vi.fn()}
        onSubtitleStyleChange={vi.fn()}
        onVoiceSettingsSave={vi.fn()}
        onVoiceInstall={vi.fn()}
        onPrepareAudio={vi.fn()}
        onTranscribe={vi.fn()}
        onOcr={vi.fn()}
        onSelectOcrRegion={vi.fn()}
        onPauseJob={vi.fn()}
        onResumeJob={vi.fn()}
        onRetryJob={vi.fn()}
        onCancelJob={vi.fn()}
      />,
    )

    expect(html).toContain('10%, 78%')
    expect(html).toContain('Chọn vùng')
    expect(html).toContain('Gemini · Cân bằng')
    expect(html).toContain('Che phụ đề gốc')
    expect(html).toContain('Arial 4.5%')
    expect(html).toContain('Sẵn sàng · PaddleOCR Local')
    expect(html).not.toContain('Chuẩn hóa audio nguồn')
  })

  it('renders PreviewPanel without blocking HUD overlays and with bottom player transport strip', () => {
    const html = renderToStaticMarkup(
      <PreviewPanel
        video={sampleVideo}
        busy={false}
        playing={false}
        currentTime={18.4}
        playbackRate={1}
        originalAudioEnabled
        sourceVolume={85}
        voiceAudioEnabled
        voiceVolume={100}
        voicePlaybackUrl={null}
        backgroundMusic={null}
        backgroundMusicEnabled={false}
        backgroundMusicVolume={20}
        backgroundMusicLoopEnabled
        backgroundMusicStartSeconds={0}
        backgroundMusicTrimStartSeconds={0}
        backgroundMusicFadeInSeconds={0}
        backgroundMusicFadeOutSeconds={0}
        backgroundMusicDuckingEnabled
        vietnameseSubtitlesEnabled
        subtitleText="Món súp Tom Yum này rất đậm đà!"
        subtitleRemoval={sampleRemoval}
        subtitleStyle={sampleStyle}
        videoTransform={sampleTransform}
        canPreviousCue
        canNextCue
        onTogglePlay={vi.fn()}
        onSeek={vi.fn()}
        onPreviousCue={vi.fn()}
        onNextCue={vi.fn()}
        onTimeUpdate={vi.fn()}
        onPlaybackStateChange={vi.fn()}
        onPlaybackEnded={vi.fn()}
        onPlaybackError={vi.fn()}
        onVoicePlaybackError={vi.fn()}
        onBackgroundMusicPlaybackError={vi.fn()}
        onVietnameseSubtitlesEnabledChange={vi.fn()}
        onOpenVideo={vi.fn()}
        onDropVideo={vi.fn()}
        onSubtitleRemovalChange={vi.fn()}
        onSubtitleStyleChange={vi.fn()}
        onVideoTransformChange={vi.fn()}
      />,
    )

    expect(html).toContain('Vừa khung')
    expect(html).toContain('16:9 · 1080p')
    expect(html).toContain('preview-footer')
    expect(html).not.toContain('Preview kết quả')
    expect(html).not.toContain('Cắt khung hình')
  })

  it('renders SubtitlePanel with single-row AI actions, SRT dropdown trigger, and quick-edit cue rows', () => {
    const html = renderToStaticMarkup(
      <SubtitlePanel
        segments={demoSegments}
        tracks={[]}
        activeTrackId={null}
        selectedId={demoSegments[0].id}
        onSelect={vi.fn()}
        busy={false}
        onImportSrt={vi.fn()}
        onExportSrt={vi.fn()}
        onTranslate={vi.fn()}
        onSynthesizeVoice={vi.fn()}
        onActivateTrack={vi.fn()}
        onUpdateSegment={vi.fn()}
        voices={[]}
        onUpdateVoice={vi.fn()}
      />,
    )

    expect(html).toContain('subtitle-actions--studio')
    expect(html).toContain('Tạo giọng')
    expect(html).toContain('SRT')
    expect(html).toContain('subtitle-card__dot--translated')
    expect(html).toContain('subtitle-card__edit')
  })

  it('renders Timeline with clean right utility pills and inline volume indicators per audio track', () => {
    const html = renderToStaticMarkup(
      <Timeline
        video={sampleVideo}
        flipHorizontal={false}
        flipVertical={false}
        segments={demoSegments}
        playing={false}
        playbackActive={false}
        currentTime={18.4}
        playbackRate={1}
        sourceAudioEnabled
        sourceVolume={85}
        sourceAudioAvailable
        voiceAudioEnabled
        voiceVolume={100}
        voiceAudioAvailable
        voiceAudioStale={false}
        backgroundMusic={null}
        backgroundMusicEnabled={false}
        backgroundMusicVolume={20}
        backgroundMusicLoopEnabled
        backgroundMusicStartSeconds={0}
        backgroundMusicTrimStartSeconds={0}
        backgroundMusicFadeInSeconds={0}
        backgroundMusicFadeOutSeconds={0}
        backgroundMusicDuckingEnabled
        vietnameseSubtitlesEnabled
        onToggleVietnameseSubtitles={vi.fn()}
        selectedId={demoSegments[0].id}
        focusRequest={null}
        busy={false}
        onTogglePlay={vi.fn()}
        onSeek={vi.fn()}
        onPlaybackRateChange={vi.fn()}
        onToggleSourceAudio={vi.fn()}
        onSourceVolumeChange={vi.fn()}
        onToggleVoiceAudio={vi.fn()}
        onVoiceVolumeChange={vi.fn()}
        onSelectBackgroundMusic={vi.fn()}
        onRemoveBackgroundMusic={vi.fn()}
        onBackgroundMusicSettingsChange={vi.fn()}
        onSelectSegment={vi.fn()}
        onUpdateSegment={vi.fn()}
        onSplitCue={vi.fn()}
        onAlignCue={vi.fn()}
        onDuplicateCue={vi.fn()}
        onDeleteCue={vi.fn()}
        onUpdateVoiceBoundary={vi.fn()}
        onNotify={vi.fn()}
      />,
    )

    expect(html).toContain('1.0x')
    expect(html).toContain('Trộn âm')
    expect(html).toContain('Nhạc nền')
    expect(html).toContain('85%')
    expect(html).toContain('100%')
    expect(html).not.toContain('transport-play')
  })
})
