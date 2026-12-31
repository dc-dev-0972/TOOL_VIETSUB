import { useEffect, useMemo, useRef, useState } from 'react'
import {
  AudioWaveform,
  Captions,
  CheckCircle2,
  Cloud,
  Download,
  Eraser,
  Gauge,
  HardDrive,
  Languages,
  LoaderCircle,
  Pause,
  Play,
  Plus,
  RotateCcw,
  ScanLine,
  Square,
  Trash2,
  Type,
  Users,
} from 'lucide-react'
import type {
  LocalJobInfo,
  OcrRegion,
  SubtitleRemovalSettings,
  SubtitleStyleSettings,
  TranslationSettingsInfo,
  VoiceSettingsInfo,
} from '../types'
import {
  createSubtitleRemovalRegion,
  getSubtitleRemovalRegions,
  maxSubtitleRemovalRegions,
  withSubtitleRemovalRegions,
} from '../lib/subtitleRemoval'
import {
  createPanelViewKey,
  readPanelViewState,
  usePanelViewStateCapture,
  usePersistentScrollPosition,
  writePanelViewState,
} from '../lib/panelViewState'
import { SubtitleStyleEditor } from './SubtitleStyleEditor'
import { TranslationSettingsEditor } from './TranslationSettingsEditor'
import { OptionPickerField, SectionCard, SegmentTab } from './Ui'

type SettingsPanelProps = {
  projectKey?: string
  sourceLanguageCode: string
  ocrLanguageCode: string
  ocrRegion: OcrRegion
  ocrProcessingProfile: string
  translationSettings: TranslationSettingsInfo
  subtitleCount: number
  subtitleSpeakers: string[]
  subtitleRemoval: SubtitleRemovalSettings
  subtitleStyle: SubtitleStyleSettings
  voiceSettings: VoiceSettingsInfo | null
  voicePreviewBusy?: boolean
  canPrepareAudio: boolean
  canRunOcr: boolean
  audioJob: LocalJobInfo | null
  transcriptionJob: LocalJobInfo | null
  ocrJob: LocalJobInfo | null
  pipelineJob: LocalJobInfo | null
  modelDownloadPercent: number | null
  jobBusy: boolean
  onLanguageSettingsChange: (
    sourceLanguageCode: string,
    ocrLanguageCode: string,
    ocrProcessingProfile: string,
  ) => void
  onTranslationSettingsChange: (settings: TranslationSettingsInfo) => void
  onSubtitleRemovalChange: (settings: SubtitleRemovalSettings) => void
  onSubtitleStyleChange: (style: SubtitleStyleSettings) => void
  onVoiceSettingsSave: (defaultVoiceId: string, speakerVoiceIds: Record<string, string>, speed: number) => void
  onVoiceInstall: (voiceId: string) => void
  onVoicePreview?: (voiceId: string, speed: number) => void
  onPrepareAudio: () => void
  onTranscribe: () => void
  onOcr: () => void
  onSelectOcrRegion: () => void
  onPauseJob: (jobId: string) => void
  onResumeJob: (jobId: string) => void
  onRetryJob: (jobId: string) => void
  onCancelJob: (jobId: string) => void
}

type SubtitleInputMode = 'audio' | 'ocr'

type SettingsViewState = {
  mode: 'subtitle' | 'dubbing'
  subtitleInputMode: SubtitleInputMode
  inputCollapsed: boolean
  translationCollapsed: boolean
  removalCollapsed: boolean
  styleCollapsed: boolean
}

type DubbingViewState = {
  defaultVoiceId: string
  speakerVoiceIds: Record<string, string>
  speed: number
  defaultCollapsed: boolean
  speakerCollapsed: boolean
  advancedCollapsed: boolean
}

type DubbingSettingsContentProps = {
  projectKey: string
  settings: VoiceSettingsInfo | null
  speakers: string[]
  busy: boolean
  previewBusy: boolean
  onSave: (defaultVoiceId: string, speakerVoiceIds: Record<string, string>, speed: number) => void
  onInstall: (voiceId: string) => void
  onPreview?: (voiceId: string, speed: number) => void
}

const normalizeSpeakerVoiceIds = (speakerVoiceIds: Record<string, string>) => Object.fromEntries(
  Object.entries(speakerVoiceIds)
    .filter(([, voiceId]) => Boolean(voiceId))
    .sort(([left], [right]) => left.localeCompare(right, 'vi')),
)

function DubbingSettingsContent({
  projectKey,
  settings,
  speakers,
  busy,
  previewBusy,
  onSave,
  onInstall,
  onPreview,
}: DubbingSettingsContentProps) {
  const viewKey = createPanelViewKey('settings', projectKey, 'dubbing-draft')
  const initialViewState = readPanelViewState<Partial<DubbingViewState>>(viewKey, {})
  const [defaultVoiceId, setDefaultVoiceId] = useState(
    initialViewState.defaultVoiceId ?? settings?.defaultVoiceId ?? '',
  )
  const [speakerVoiceIds, setSpeakerVoiceIds] = useState<Record<string, string>>(
    initialViewState.speakerVoiceIds ?? settings?.speakerVoiceIds ?? {},
  )
  const [speed, setSpeed] = useState(initialViewState.speed ?? settings?.speed ?? 0)
  const [defaultCollapsed, setDefaultCollapsed] = useState(initialViewState.defaultCollapsed ?? false)
  const [speakerCollapsed, setSpeakerCollapsed] = useState(initialViewState.speakerCollapsed ?? speakers.length === 0)
  const [advancedCollapsed, setAdvancedCollapsed] = useState(initialViewState.advancedCollapsed ?? true)
  const settingsVersion = settings
    ? JSON.stringify([settings.defaultVoiceId, settings.speakerVoiceIds, settings.speed])
    : ''
  const lastSettingsVersion = useRef(settingsVersion)

  usePanelViewStateCapture(() => {
    writePanelViewState(viewKey, {
      defaultVoiceId,
      speakerVoiceIds,
      speed,
      defaultCollapsed,
      speakerCollapsed,
      advancedCollapsed,
    } satisfies DubbingViewState)
  })

  useEffect(() => {
    writePanelViewState(viewKey, {
      defaultVoiceId,
      speakerVoiceIds,
      speed,
      defaultCollapsed,
      speakerCollapsed,
      advancedCollapsed,
    } satisfies DubbingViewState)
  }, [advancedCollapsed, defaultCollapsed, defaultVoiceId, speakerCollapsed, speed, speakerVoiceIds, viewKey])

  useEffect(() => {
    if (settingsVersion === lastSettingsVersion.current) return
    lastSettingsVersion.current = settingsVersion
    setDefaultVoiceId(settings?.defaultVoiceId ?? '')
    setSpeakerVoiceIds(settings?.speakerVoiceIds ?? {})
    setSpeed(settings?.speed ?? 0)
  }, [settings, settingsVersion])

  const voices = settings?.voices ?? []
  const selectedVoice = voices.find((voice) => voice.voiceId === defaultVoiceId)
  const defaultVoiceOptions = useMemo(() => voices.map((voice) => ({
    value: voice.voiceId,
    label: voice.displayName,
    description: `${voice.gender} · ${voice.region}`,
    meta: voice.style,
    badge: voice.isCloud ? 'ONLINE' : voice.installed ? 'LOCAL · SẴN SÀNG' : 'LOCAL · CẦN CÀI',
    icon: voice.isCloud ? <Cloud size={15} /> : <HardDrive size={15} />,
  })), [voices])
  const speakerOptions = useMemo(() => ([
    {
      value: '',
      label: 'Theo giọng mặc định',
      description: 'Dùng giọng mặc định của dự án cho speaker này.',
      badge: 'MẶC ĐỊNH',
    },
    ...defaultVoiceOptions,
  ]), [defaultVoiceOptions])
  const assignedCount = speakers.filter((speaker) => Boolean(speakerVoiceIds[speaker])).length
  const isDirty = Boolean(settings) && (
    defaultVoiceId !== settings?.defaultVoiceId
      || speed !== settings?.speed
      || JSON.stringify(normalizeSpeakerVoiceIds(speakerVoiceIds))
        !== JSON.stringify(normalizeSpeakerVoiceIds(settings?.speakerVoiceIds ?? {}))
  )

  const renderPreviewButton = (voiceId: string, label = 'Nghe thử') => {
    const voice = voices.find((item) => item.voiceId === voiceId)
    if (!voice?.isCloud) return null
    const canPreview = Boolean(onPreview && settings?.fptApiKeyConfigured)
    return (
      <button
        type="button"
        className="dubbing-voice-preview"
        disabled={busy || previewBusy || !canPreview}
        title={canPreview ? 'Nghe thử giọng online' : 'Cấu hình API key FPT.AI trong Kho giọng để nghe thử'}
        onClick={() => onPreview?.(voiceId, speed)}
      >
        <Play size={12} />
        {previewBusy ? 'Đang phát…' : label}
      </button>
    )
  }

  if (!settings) {
    return (
      <section className="dubbing-settings-empty" role="status">
        <AudioWaveform size={24} />
        <strong>Chưa có dự án để chọn giọng</strong>
        <span>Mở hoặc tạo một dự án trước khi cấu hình thuyết minh.</span>
      </section>
    )
  }

  return (
    <div className="dubbing-settings">
      <SectionCard
        title="Giọng mặc định"
        icon={<AudioWaveform size={15} />}
        collapsed={defaultCollapsed}
        onToggle={() => setDefaultCollapsed((value) => !value)}
        summary={selectedVoice?.displayName ?? 'Chưa chọn'}
      >
        <div className="dubbing-default-voice">
          <OptionPickerField
            label="Giọng của dự án"
            value={defaultVoiceId}
            disabled={busy || !voices.length}
            dialogTitle="Chọn giọng mặc định"
            dialogDescription="Giọng này được dùng cho các câu chưa được gán giọng riêng."
            searchable={voices.length > 6}
            searchPlaceholder="Tìm giọng mặc định…"
            emptyMessage="Chưa có giọng đọc khả dụng."
            options={defaultVoiceOptions}
            onChange={setDefaultVoiceId}
          />
          {selectedVoice ? (
            <div className="dubbing-selected-voice">
              <span className="dubbing-selected-voice__icon">
                {selectedVoice.isCloud ? <Cloud size={15} /> : <HardDrive size={15} />}
              </span>
              <span className="dubbing-selected-voice__copy">
                <strong>{selectedVoice.displayName}</strong>
                <small>{selectedVoice.gender} · {selectedVoice.region}</small>
              </span>
              <span className={`dubbing-voice-status${selectedVoice.installed || selectedVoice.isCloud ? ' is-ready' : ''}`}>
                {selectedVoice.isCloud ? 'Online' : selectedVoice.installed ? 'Sẵn sàng' : 'Chưa cài'}
              </span>
              {renderPreviewButton(selectedVoice.voiceId)}
              {selectedVoice.requiresInstall && !selectedVoice.installed ? (
                <button
                  type="button"
                  className="dubbing-voice-install"
                  disabled={busy}
                  onClick={() => onInstall(selectedVoice.voiceId)}
                >
                  <Download size={12} /> Cài model
                </button>
              ) : null}
            </div>
          ) : null}
          {selectedVoice?.isCloud && !settings.fptApiKeyConfigured ? (
            <p className="dubbing-settings__notice dubbing-settings__notice--warning">
              Cần API key FPT.AI trong Kho giọng để dùng giọng online.
            </p>
          ) : null}
        </div>
      </SectionCard>

      <SectionCard
        title="Phân vai speaker"
        icon={<Users size={15} />}
        collapsed={speakerCollapsed}
        onToggle={() => setSpeakerCollapsed((value) => !value)}
        summary={`${assignedCount}/${speakers.length}`}
      >
        {speakers.length ? (
          <div className="dubbing-speaker-list">
            {speakers.map((speaker) => {
              const selectedSpeakerVoiceId = speakerVoiceIds[speaker] ?? ''
              const effectiveVoiceId = selectedSpeakerVoiceId || defaultVoiceId
              const effectiveVoice = voices.find((voice) => voice.voiceId === effectiveVoiceId)
              return (
                <div key={speaker} className="dubbing-speaker-row">
                  <div className="dubbing-speaker-row__identity">
                    <span className="dubbing-speaker-row__avatar">{speaker.slice(0, 1).toUpperCase()}</span>
                    <span>
                      <strong>{speaker}</strong>
                      <small>{selectedSpeakerVoiceId ? 'Giọng riêng' : 'Theo mặc định'}</small>
                    </span>
                  </div>
                  <div className="dubbing-speaker-row__controls">
                    <OptionPickerField
                      label={`Giọng của ${speaker}`}
                      value={selectedSpeakerVoiceId}
                      disabled={busy || !voices.length}
                      dialogTitle={`Chọn giọng cho ${speaker}`}
                      dialogDescription="Lựa chọn này áp dụng cho tất cả câu của speaker khi chưa có giọng riêng cho từng câu."
                      searchable={voices.length > 6}
                      searchPlaceholder={`Tìm giọng cho ${speaker}…`}
                      options={speakerOptions}
                      onChange={(value) => setSpeakerVoiceIds((current) => ({
                        ...current,
                        [speaker]: value,
                      }))}
                    />
                    {effectiveVoice ? renderPreviewButton(effectiveVoice.voiceId) : null}
                  </div>
                </div>
              )
            })}
          </div>
        ) : (
          <p className="voice-empty-note">Chưa có speaker trong phụ đề.</p>
        )}
      </SectionCard>

      <SectionCard
        title="Tốc độ & đồng bộ"
        icon={<Gauge size={15} />}
        collapsed={advancedCollapsed}
        onToggle={() => setAdvancedCollapsed((value) => !value)}
        summary={speed === 0 ? 'Tự nhiên' : speed > 0 ? `+${speed}` : `${speed}`}
      >
        <label className="dubbing-speed-control">
          <span><Gauge size={14} /> Tốc độ đọc: <strong>{speed > 0 ? `+${speed}` : speed}</strong></span>
          <input
            type="range"
            min={-3}
            max={3}
            step={1}
            value={speed}
            disabled={busy}
            onChange={(event) => setSpeed(Number(event.target.value))}
          />
          <div className="dubbing-speed-control__scale"><span>Chậm</span><span>Tự nhiên</span><span>Nhanh</span></div>
        </label>
        <div className="voice-timeline-policy">
          <Gauge size={16} />
          <div>
            <strong>Khớp timeline an toàn</strong>
            <small>
              {settings.phraseSynthesisEnabled ? 'Theo cụm thoại' : 'Từng cue'} ·{' '}
              mượn tối đa {(settings.timelineMaximumBorrowMilliseconds / 1000).toFixed(1)}s · ≤ {settings.timelinePreferredTempo.toFixed(2)}x
            </small>
          </div>
        </div>
      </SectionCard>

      <div className="dubbing-settings__save-row">
        <span>{assignedCount} giọng riêng · tốc độ {speed > 0 ? `+${speed}` : speed}</span>
        <button
          type="button"
          className="voice-save-button"
          disabled={busy || !defaultVoiceId || !isDirty}
          onClick={() => onSave(defaultVoiceId, normalizeSpeakerVoiceIds(speakerVoiceIds), speed)}
        >
          <CheckCircle2 size={14} />
          {isDirty ? 'Lưu thiết lập' : 'Đã lưu'}
        </button>
      </div>
    </div>
  )
}

const terminalStates = ['completed', 'cancelled']

const formatTokenCount = (value: number) => new Intl.NumberFormat('vi-VN').format(Math.max(0, value))

const translationProviderLabels: Record<TranslationSettingsInfo['provider'], string> = {
  local: 'Local',
  openai: 'OpenAI',
  gemini: 'Gemini',
  deepseek: 'DeepSeek',
  groq: 'Groq',
}

const translationQualityLabels: Record<TranslationSettingsInfo['qualityMode'], string> = {
  fast: 'Nhanh',
  balanced: 'Cân bằng',
  high: 'Cao',
}

const workflowStatusLabel = (job: LocalJobInfo | null, completedLabel: string) => {
  if (!job) return null
  if (job.status === 'completed') return completedLabel
  if (job.status === 'failed') return 'Cần thử lại'
  if (job.status === 'cancelled') return 'Đã hủy'
  if (job.status === 'paused') return 'Đang tạm dừng'
  return 'Đang xử lý'
}

export function SettingsPanel({
  projectKey = 'workspace',
  sourceLanguageCode,
  ocrLanguageCode,
  ocrRegion,
  ocrProcessingProfile,
  translationSettings,
  subtitleCount,
  subtitleSpeakers,
  subtitleRemoval,
  subtitleStyle,
  voiceSettings,
  voicePreviewBusy = false,
  canPrepareAudio,
  canRunOcr,
  audioJob,
  transcriptionJob,
  ocrJob,
  pipelineJob,
  modelDownloadPercent,
  jobBusy,
  onLanguageSettingsChange,
  onTranslationSettingsChange,
  onSubtitleRemovalChange,
  onSubtitleStyleChange,
  onVoiceSettingsSave,
  onVoiceInstall,
  onVoicePreview,
  onPrepareAudio,
  onTranscribe,
  onOcr,
  onSelectOcrRegion,
  onPauseJob,
  onResumeJob,
  onRetryJob,
  onCancelJob,
}: SettingsPanelProps) {
  const settingsViewKey = createPanelViewKey('settings', projectKey)
  const settingsScrollKey = createPanelViewKey('settings', projectKey, 'scroll')
  const initialViewState = readPanelViewState<Partial<SettingsViewState>>(settingsViewKey, {})
  const panelScrollRef = useRef<HTMLDivElement>(null)
  usePersistentScrollPosition(panelScrollRef, settingsScrollKey)

  const [mode, setMode] = useState<'subtitle' | 'dubbing'>(initialViewState.mode ?? 'subtitle')
  const [subtitleInputMode, setSubtitleInputMode] = useState<SubtitleInputMode>(() => (
    initialViewState.subtitleInputMode
      ?? (ocrJob && !transcriptionJob ? 'ocr' : canPrepareAudio ? 'audio' : 'ocr')
  ))
  const [inputCollapsed] = useState(initialViewState.inputCollapsed ?? false)
  const [translationCollapsed, setTranslationCollapsed] = useState(initialViewState.translationCollapsed ?? true)
  const [removalCollapsed, setRemovalCollapsed] = useState(initialViewState.removalCollapsed ?? true)
  const [styleCollapsed, setStyleCollapsed] = useState(initialViewState.styleCollapsed ?? true)

  usePanelViewStateCapture(() => {
    writePanelViewState(settingsViewKey, {
      mode,
      subtitleInputMode,
      inputCollapsed,
      translationCollapsed,
      removalCollapsed,
      styleCollapsed,
    } satisfies SettingsViewState)
    if (panelScrollRef.current) {
      writePanelViewState(settingsScrollKey, panelScrollRef.current.scrollTop)
    }
  })

  useEffect(() => {
    writePanelViewState(settingsViewKey, {
      mode,
      subtitleInputMode,
      inputCollapsed,
      translationCollapsed,
      removalCollapsed,
      styleCollapsed,
    } satisfies SettingsViewState)
  }, [inputCollapsed, mode, removalCollapsed, settingsViewKey, styleCollapsed, subtitleInputMode, translationCollapsed])
  const jobs = [pipelineJob, ocrJob, transcriptionJob, audioJob]
    .filter((job): job is LocalJobInfo => job !== null)
    .filter((job, index, items) => items.findIndex((item) => item.jobId === job.jobId) === index)
  const displayJob = jobs.find((job) => ['pending', 'running', 'paused', 'interrupted'].includes(job.status))
    ?? jobs[0]
  const canStart = !displayJob || terminalStates.includes(displayJob.status)
  const removalRegions = getSubtitleRemovalRegions(subtitleRemoval)
  const isAudioWorkflow = subtitleInputMode === 'audio'
  const isOcrWorkflow = subtitleInputMode === 'ocr'
  const audioWorkflowStatus = workflowStatusLabel(transcriptionJob, 'Sẵn sàng')
  const ocrWorkflowStatus = workflowStatusLabel(ocrJob, 'Sẵn sàng')

  useEffect(() => {
    if (!canPrepareAudio && canRunOcr) {
      setSubtitleInputMode('ocr')
    }
  }, [canPrepareAudio, canRunOcr])

  const addRemovalRegion = () => {
    if (jobBusy || removalRegions.length >= maxSubtitleRemovalRegions) return
    const region = createSubtitleRemovalRegion(removalRegions.length)
    onSubtitleRemovalChange(withSubtitleRemovalRegions(
      { ...subtitleRemoval, enabled: true },
      [...removalRegions, region],
    ))
  }

  const removeRemovalRegion = (regionId: string) => {
    if (jobBusy) return
    const nextRegions = removalRegions.filter((region) => region.id !== regionId)
    onSubtitleRemovalChange(withSubtitleRemovalRegions(
      { ...subtitleRemoval, enabled: nextRegions.length > 0 && subtitleRemoval.enabled },
      nextRegions,
    ))
  }

  const jobTitle = () => {
    if (!displayJob) return isAudioWorkflow ? 'Chưa tạo phụ đề từ âm thanh' : 'Chưa quét phụ đề bằng OCR'
    const jobName: Record<string, string> = {
      EXTRACT_AUDIO: 'Chuẩn hóa audio',
      TRANSCRIBE_LOCAL: 'Nhận dạng giọng nói',
      OCR_LOCAL: 'Nhận dạng phụ đề cứng',
      TRANSLATE_LOCAL: 'Dịch sang tiếng Việt',
      TRANSLATE_CLOUD: 'Dịch sang tiếng Việt bằng cloud',
      SYNTHESIZE_VOICE_LOCAL: 'Tạo giọng Việt',
      SYNTHESIZE_VOICE_CLOUD: 'Tạo giọng Việt bằng FPT.AI',
      EXPORT_VIDEO_LOCAL: 'Đồng bộ và xuất video',
    }
    const name = jobName[displayJob.jobType] ?? 'Xử lý local'
    if (displayJob.status === 'running') {
      return `Đang ${name.toLocaleLowerCase('vi')}`
    }
    if (displayJob.status === 'paused') return 'Đã tạm dừng'
    if (displayJob.status === 'interrupted') return 'Bị gián đoạn'
    if (displayJob.status === 'failed' && displayJob.errorCode === 'VOICE_TIMING_REVIEW_REQUIRED') {
      return 'Cần kiểm duyệt thời lượng'
    }
    if (displayJob.status === 'failed') return 'Xử lý thất bại'
    if (displayJob.status === 'cancelled') return 'Đã hủy công việc'
    if (displayJob.status === 'pending') return 'Đang chờ xử lý'
    return `${name} đã hoàn tất`
  }

  return (
    <aside className="panel settings-panel" aria-label="Thiết lập xử lý">
      <div className="panel-mode-tabs" role="tablist" aria-label="Chế độ biên tập">
        <SegmentTab
          active={mode === 'subtitle'}
          icon={<Captions size={16} />}
          label="Phụ đề"
          onClick={() => setMode('subtitle')}
        />
        <SegmentTab
          active={mode === 'dubbing'}
          icon={<AudioWaveform size={16} />}
          label="Thuyết minh"
          onClick={() => setMode('dubbing')}
        />
      </div>

      <div ref={panelScrollRef} className="panel-scroll">
        {mode === 'subtitle' ? (
          <>
        <section className="subtitle-input-method subtitle-input-method--compact" aria-label="Nguồn tạo phụ đề">
          <div className="subtitle-input-method__options" role="radiogroup" aria-label="Nguồn tạo phụ đề">
            <button
              type="button"
              role="radio"
              aria-checked={isAudioWorkflow}
              className={`subtitle-input-method__option${isAudioWorkflow ? ' is-selected' : ''}`}
              disabled={!canPrepareAudio || jobBusy}
              onClick={() => setSubtitleInputMode('audio')}
              title={!canPrepareAudio ? 'Video không có audio' : 'Nhận dạng giọng nói (Whisper Local)'}
            >
              <AudioWaveform size={14} />
              <span>Âm thanh</span>
              {audioWorkflowStatus ? <em>{audioWorkflowStatus}</em> : null}
            </button>

            <button
              type="button"
              role="radio"
              aria-checked={isOcrWorkflow}
              className={`subtitle-input-method__option${isOcrWorkflow ? ' is-selected' : ''}`}
              disabled={!canRunOcr || jobBusy}
              onClick={() => setSubtitleInputMode('ocr')}
              title="Quét chữ cứng trên video (PaddleOCR Local)"
            >
              <ScanLine size={14} />
              <span>Quét OCR</span>
              {ocrWorkflowStatus ? <em>{ocrWorkflowStatus}</em> : null}
            </button>
          </div>
        </section>

        {isAudioWorkflow ? (
          <div className="settings-inspector-group" aria-label="Cấu hình nhận dạng giọng nói">
            <OptionPickerField
              label="Ngôn ngữ"
              inline
              value={sourceLanguageCode}
              disabled={jobBusy}
              options={[
                ...(!['auto', 'zh', 'en'].includes(sourceLanguageCode) ? [{
                  value: sourceLanguageCode,
                  label: `Đã phát hiện: ${sourceLanguageCode}`,
                }] : []),
                { value: 'auto', label: 'Tự động', badge: 'KHUYẾN NGHỊ' },
                { value: 'zh', label: 'Tiếng Trung' },
                { value: 'en', label: 'Tiếng Anh' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                value,
                ocrLanguageCode,
                ocrProcessingProfile,
              )}
            />

            <div className="field-group field-group--inline">
              <span className="field-label">Mô hình</span>
              <div className="option-picker-static option-picker-static--inline">
                <span>Whisper Base</span>
                <em>LOCAL</em>
              </div>
            </div>
          </div>
        ) : (
          <div className="settings-inspector-group" aria-label="Cấu hình quét OCR">
            <OptionPickerField
              label="Ngôn ngữ"
              inline
              value={sourceLanguageCode}
              disabled={jobBusy}
              options={[
                ...(!['auto', 'zh', 'en'].includes(sourceLanguageCode) ? [{
                  value: sourceLanguageCode,
                  label: `Đã phát hiện: ${sourceLanguageCode}`,
                }] : []),
                { value: 'auto', label: 'Tự động', badge: 'KHUYẾN NGHỊ' },
                { value: 'zh', label: 'Tiếng Trung' },
                { value: 'en', label: 'Tiếng Anh' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                value,
                ocrLanguageCode,
                ocrProcessingProfile,
              )}
            />

            <div className="field-group field-group--inline">
              <span className="field-label">Vùng quét</span>
              <div className="ocr-region-inline">
                <span
                  className="ocr-region-inline__coords"
                  title={`Vùng quét: ${Math.round(ocrRegion.x * 100)}%, ${Math.round(ocrRegion.y * 100)}% · ${Math.round(ocrRegion.width * 100)}×${Math.round(ocrRegion.height * 100)}%`}
                >
                  {Math.round(ocrRegion.x * 100)}%, {Math.round(ocrRegion.y * 100)}%
                </span>
                <button
                  type="button"
                  className="ocr-region-inline__btn"
                  disabled={!canRunOcr || jobBusy}
                  onClick={onSelectOcrRegion}
                >
                  Chọn vùng
                </button>
              </div>
            </div>

            <OptionPickerField
              label="Tốc độ"
              inline
              value={ocrProcessingProfile}
              disabled={jobBusy}
              options={[
                { value: 'FAST', label: 'Nhanh' },
                { value: 'BALANCED', label: 'Cân bằng', badge: 'KHUYẾN NGHỊ' },
                { value: 'ACCURATE', label: 'Chính xác' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                sourceLanguageCode,
                ocrLanguageCode,
                value,
              )}
            />

            <OptionPickerField
              label="Chữ OCR"
              inline
              value={ocrLanguageCode}
              disabled={jobBusy}
              options={[
                { value: 'auto', label: 'Theo gốc', badge: 'KHUYẾN NGHỊ' },
                { value: 'zh', label: 'Tiếng Trung' },
                { value: 'en', label: 'Tiếng Anh' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                sourceLanguageCode,
                value,
                ocrProcessingProfile,
              )}
            />
          </div>
        )}

        <div className="settings-section-divider" aria-hidden="true" />

        <div className="settings-accordion-stack">
        <SectionCard
          title="Dịch tiếng Việt"
          icon={<Languages size={15} />}
          collapsed={translationCollapsed}
          onToggle={() => setTranslationCollapsed((value) => !value)}
          summary={translationSettings.provider === 'local'
            ? translationProviderLabels.local
            : `${translationProviderLabels[translationSettings.provider]} · ${translationQualityLabels[translationSettings.qualityMode]}`}
        >
          <TranslationSettingsEditor
            settings={translationSettings}
            sourceLanguageCode={sourceLanguageCode}
            subtitleCount={subtitleCount}
            disabled={jobBusy}
            onSave={onTranslationSettingsChange}
          />
        </SectionCard>

        <SectionCard
          title="Che phụ đề gốc"
          icon={<Eraser size={15} />}
          collapsed={removalCollapsed}
          onToggle={() => setRemovalCollapsed((value) => !value)}
          summary={subtitleRemoval.mode === 'blur' ? 'Làm mờ' : 'Che mềm'}
          headerControl={(
            <button
              type="button"
              role="switch"
              aria-checked={subtitleRemoval.enabled}
              aria-label={subtitleRemoval.enabled ? 'Tắt che phụ đề gốc' : 'Bật che phụ đề gốc'}
              className="section-card__inline-switch"
              disabled={jobBusy}
              onClick={(event) => {
                event.stopPropagation()
                const enabled = !subtitleRemoval.enabled
                const regions = getSubtitleRemovalRegions(subtitleRemoval)
                onSubtitleRemovalChange(withSubtitleRemovalRegions(
                  { ...subtitleRemoval, enabled },
                  enabled && regions.length === 0
                    ? [createSubtitleRemovalRegion(0)]
                    : regions,
                ))
              }}
            >
              <span className={`switch ${subtitleRemoval.enabled ? 'is-checked' : ''}`} aria-hidden="true">
                <span className="switch-thumb" />
              </span>
            </button>
          )}
        >
          <OptionPickerField
            label="Kiểu che"
            inline
            value={subtitleRemoval.mode}
            disabled={!subtitleRemoval.enabled || jobBusy}
            options={[
              { value: 'blur', label: 'Làm mờ', badge: 'KHUYẾN NGHỊ' },
              { value: 'cover', label: 'Che mềm' },
            ]}
            onChange={(value) => onSubtitleRemovalChange({
              ...subtitleRemoval,
              mode: value as SubtitleRemovalSettings['mode'],
            })}
          />

          <div className="subtitle-removal-regions">
            <div className="subtitle-removal-regions__heading">
              <strong>{removalRegions.length}/{maxSubtitleRemovalRegions} vùng</strong>
              <div className="subtitle-removal-regions__btns">
                <button
                  type="button"
                  disabled={jobBusy}
                  onClick={() => onSubtitleRemovalChange({
                    ...subtitleRemoval,
                    x: 0.05,
                    y: 0.70,
                    width: 0.90,
                    height: 0.16,
                    regions: [{
                      id: 'primary',
                      x: 0.05,
                      y: 0.70,
                      width: 0.90,
                      height: 0.16,
                    }],
                  })}
                >
                  Đặt lại
                </button>
                <button
                  type="button"
                  className="subtitle-removal-add"
                  disabled={jobBusy || removalRegions.length >= maxSubtitleRemovalRegions}
                  onClick={addRemovalRegion}
                >
                  <Plus size={13} />
                  Thêm
                </button>
              </div>
            </div>
            <div className="subtitle-removal-region-list">
              {removalRegions.map((region, index) => (
                <div className="subtitle-removal-region-item" key={region.id}>
                  <span className="subtitle-removal-region-index">{index + 1}</span>
                  <span className="subtitle-removal-region-size">
                    {Math.round(region.x * 100)}, {Math.round(region.y * 100)} ·{' '}
                    {Math.round(region.width * 100)}×{Math.round(region.height * 100)}%
                  </span>
                  <button
                    type="button"
                    aria-label={`Xóa vùng che ${index + 1}`}
                    title={`Xóa vùng che ${index + 1}`}
                    disabled={jobBusy}
                    onClick={() => removeRemovalRegion(region.id)}
                  >
                    <Trash2 size={13} />
                  </button>
                </div>
              ))}
            </div>
          </div>
        </SectionCard>

        <SectionCard
          title="Kiểu phụ đề"
          icon={<Type size={15} />}
          collapsed={styleCollapsed}
          onToggle={() => setStyleCollapsed((value) => !value)}
          summary={(
            <span className="settings-style-summary">
              <span className="settings-style-summary__aa">Aa</span>
              <span>{subtitleStyle.fontFamily} {subtitleStyle.fontSizePercent.toFixed(1)}%</span>
            </span>
          )}
        >
          <SubtitleStyleEditor
            style={subtitleStyle}
            disabled={jobBusy}
            onChange={onSubtitleStyleChange}
          />
        </SectionCard>
        </div>
          </>
        ) : (
          <DubbingSettingsContent
            projectKey={projectKey}
            settings={voiceSettings}
            speakers={subtitleSpeakers}
            busy={jobBusy}
            previewBusy={voicePreviewBusy}
            onSave={onVoiceSettingsSave}
            onInstall={onVoiceInstall}
            onPreview={onVoicePreview}
          />
        )}
      </div>

      {mode === 'subtitle' ? <footer className="panel-footer processing-footer processing-footer--studio">
        {modelDownloadPercent !== null ? (
          <div className="processing-footer__status" aria-live="polite">
            <LoaderCircle className="spin" size={14} />
            <div className="processing-footer__copy">
              <strong>Đang chuẩn bị AI local · {Math.round(modelDownloadPercent)}%</strong>
            </div>
          </div>
        ) : displayJob ? (
          <div className="processing-footer__status" aria-live="polite">
            <span className={`job-state-dot job-state-dot--${displayJob.status}`} />
            <div className="processing-footer__copy">
              <strong>{jobTitle()}</strong>
              <span title={displayJob.errorMessage ?? displayJob.progressMessage ?? undefined}>
                {displayJob.status === 'failed' && displayJob.errorCode
                  ? `${displayJob.errorCode} · ${displayJob.errorMessage ?? 'Không có mô tả lỗi'}`
                  : displayJob.progressMessage
                    ? `${Math.round(displayJob.progressPercent)}% · ${displayJob.progressMessage}`
                    : `${Math.round(displayJob.progressPercent)}% · ${displayJob.currentStep ?? displayJob.jobType}`}
              </span>
              {displayJob.translationMetrics && displayJob.jobType === 'TRANSLATE_CLOUD' ? (
                <span>
                  {formatTokenCount(displayJob.translationMetrics.inputTokens + displayJob.translationMetrics.outputTokens)} token
                  {' · '}{displayJob.translationMetrics.apiRequests} req
                  {displayJob.translationMetrics.cacheHitScenes > 0
                    ? ` · ${displayJob.translationMetrics.cacheHitScenes} cache`
                    : ''}
                </span>
              ) : null}
              {displayJob.voiceMetrics && displayJob.jobType.startsWith('SYNTHESIZE_VOICE_') ? (
                <span>
                  {displayJob.voiceMetrics.completedCues}/{displayJob.voiceMetrics.totalCues} cue
                  {(displayJob.voiceMetrics.timingWarningCues ?? 0) > 0
                    ? ` · ${displayJob.voiceMetrics.timingWarningCues} cảnh báo`
                    : ''}
                </span>
              ) : null}
              {displayJob.recognitionMetrics && displayJob.status === 'completed' ? (
                <span>
                  {(displayJob.recognitionMetrics.elapsedSeconds / 60).toFixed(1)} phút
                  {displayJob.recognitionMetrics.realtimeFactor > 0
                    ? ` · ${(1 / displayJob.recognitionMetrics.realtimeFactor).toFixed(1)}x`
                    : ''}
                </span>
              ) : null}
            </div>
          </div>
        ) : (
          <div className="processing-footer__status processing-footer__status--idle">
            <span className="job-state-dot job-state-dot--ready" />
            <span>{isAudioWorkflow ? 'Sẵn sàng · Whisper Local' : 'Sẵn sàng · PaddleOCR Local'}</span>
          </div>
        )}

        {modelDownloadPercent !== null || displayJob?.status === 'running' ? (
          <div className="processing-footer__bar" role="progressbar" aria-valuenow={Math.round(modelDownloadPercent ?? displayJob?.progressPercent ?? 0)} aria-valuemin={0} aria-valuemax={100}>
            <span style={{ width: `${Math.min(100, Math.max(2, modelDownloadPercent ?? displayJob?.progressPercent ?? 0))}%` }} />
          </div>
        ) : null}

        <div className="processing-footer__actions">
          {canStart ? (
            <button
              type="button"
              className="prepare-audio-button"
              disabled={isAudioWorkflow ? !canPrepareAudio || jobBusy : !canRunOcr || jobBusy}
              onClick={isAudioWorkflow ? onTranscribe : onOcr}
              title={isAudioWorkflow ? 'Tạo phụ đề từ âm thanh (Whisper)' : 'Chọn vùng và quét OCR'}
            >
              {jobBusy ? <LoaderCircle className="spin" size={14} /> : isAudioWorkflow ? <AudioWaveform size={14} /> : <ScanLine size={14} />}
              <span>{isAudioWorkflow ? 'Tạo phụ đề' : 'Quét OCR'}</span>
            </button>
          ) : null}
          {isAudioWorkflow && canStart && (!audioJob || terminalStates.includes(audioJob.status)) ? (
            <button
              type="button"
              className="processing-footer__secondary-icon"
              title="Chỉ chuẩn hóa audio WAV 16 kHz"
              aria-label="Chuẩn hóa audio nguồn"
              disabled={!canPrepareAudio || jobBusy}
              onClick={onPrepareAudio}
            >
              {audioJob?.status === 'completed' ? <CheckCircle2 size={15} /> : <AudioWaveform size={15} />}
            </button>
          ) : null}
          {displayJob?.status === 'running' ? (
            <>
              <button type="button" className="processing-footer__ctrl-btn" title="Tạm dừng" aria-label="Tạm dừng công việc" disabled={jobBusy} onClick={() => onPauseJob(displayJob.jobId)}><Pause size={14} /> Tạm dừng</button>
              <button type="button" className="processing-footer__ctrl-btn is-danger" title="Hủy" aria-label="Hủy công việc" disabled={jobBusy} onClick={() => onCancelJob(displayJob.jobId)}><Square size={13} /> Hủy</button>
            </>
          ) : null}
          {displayJob && ['paused', 'interrupted'].includes(displayJob.status) ? (
            <>
              <button type="button" className="prepare-audio-button" disabled={jobBusy} onClick={() => onResumeJob(displayJob.jobId)}><Play size={14} /> Tiếp tục</button>
              <button type="button" className="processing-footer__ctrl-btn is-danger" title="Hủy" aria-label="Hủy công việc" disabled={jobBusy} onClick={() => onCancelJob(displayJob.jobId)}><Square size={13} /></button>
            </>
          ) : null}
          {displayJob?.status === 'failed' && !['VOICE_TIMING_REVIEW_REQUIRED', 'VOICE_DURATION_INVALID'].includes(displayJob.errorCode ?? '') ? (
            <button type="button" className="prepare-audio-button" disabled={jobBusy} onClick={() => onRetryJob(displayJob.jobId)}><RotateCcw size={14} /> Thử lại</button>
          ) : null}
          {displayJob?.status === 'failed' && ['VOICE_TIMING_REVIEW_REQUIRED', 'VOICE_DURATION_INVALID'].includes(displayJob.errorCode ?? '') ? (
            <span className="voice-review-required-action">Sửa các câu được đánh dấu rồi tạo giọng lại</span>
          ) : null}
        </div>
      </footer> : null}
    </aside>
  )
}
