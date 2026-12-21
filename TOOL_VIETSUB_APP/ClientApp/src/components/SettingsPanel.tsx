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
  Sparkles,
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
import { OptionPickerField, SectionCard, SegmentTab, Toggle } from './Ui'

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
  const [speakerCollapsed, setSpeakerCollapsed] = useState(initialViewState.speakerCollapsed ?? false)
  const [advancedCollapsed, setAdvancedCollapsed] = useState(initialViewState.advancedCollapsed ?? false)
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
      <section className="dubbing-settings__intro" aria-labelledby="dubbing-settings-title">
        <div>
          <span className="dubbing-settings__eyebrow">GIỌNG ĐỌC THUYẾT MINH</span>
          <h2 id="dubbing-settings-title">Chọn giọng và phân vai</h2>
          <p>Chọn giọng mặc định cho toàn bộ video, sau đó gán giọng riêng cho từng speaker khi cần.</p>
        </div>
        <div className="dubbing-settings__metrics" aria-label="Tóm tắt phân vai">
          <span><strong>{speakers.length}</strong> speaker</span>
          <span><strong>{assignedCount}</strong> đã phân vai</span>
        </div>
      </section>

      <SectionCard
        title="GIỌNG MẶC ĐỊNH"
        icon={<AudioWaveform size={16} />}
        collapsed={defaultCollapsed}
        onToggle={() => setDefaultCollapsed((value) => !value)}
        badge="BẮT BUỘC"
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
                <small>{selectedVoice.gender} · {selectedVoice.region} · {selectedVoice.style}</small>
              </span>
              <span className={`dubbing-voice-status${selectedVoice.installed || selectedVoice.isCloud ? ' is-ready' : ''}`}>
                {selectedVoice.isCloud ? 'ONLINE' : selectedVoice.installed ? 'SẴN SÀNG' : 'CHƯA CÀI'}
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
          ) : (
            <p className="dubbing-settings__notice">Chọn một giọng để các câu chưa phân vai có thể tạo audio.</p>
          )}
          {selectedVoice?.isCloud && !settings.fptApiKeyConfigured ? (
            <p className="dubbing-settings__notice dubbing-settings__notice--warning">
              Giọng online cần API key FPT.AI. Bạn vẫn có thể lưu lựa chọn và cấu hình key trong Kho giọng.
            </p>
          ) : null}
        </div>
      </SectionCard>

      <SectionCard
        title="PHÂN VAI THEO SPEAKER"
        icon={<Users size={16} />}
        collapsed={speakerCollapsed}
        onToggle={() => setSpeakerCollapsed((value) => !value)}
        badge={`${assignedCount}/${speakers.length || 0}`}
      >
        <p className="dubbing-settings__section-helper">Mỗi speaker có thể dùng giọng khác nhau. Để trống nếu muốn dùng giọng mặc định.</p>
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
          <p className="voice-empty-note">Chưa có speaker trong danh sách phụ đề. Giọng mặc định vẫn được dùng.</p>
        )}
      </SectionCard>

      <SectionCard
        title="TỐC ĐỘ VÀ ĐỒNG BỘ"
        icon={<Gauge size={16} />}
        collapsed={advancedCollapsed}
        onToggle={() => setAdvancedCollapsed((value) => !value)}
        badge="AN TOÀN"
      >
        <label className="dubbing-speed-control">
          <span><Gauge size={14} /> Tốc độ giọng đọc: <strong>{speed > 0 ? `+${speed}` : speed}</strong></span>
          <input
            type="range"
            min={-3}
            max={3}
            step={1}
            value={speed}
            disabled={busy}
            onChange={(event) => setSpeed(Number(event.target.value))}
          />
          <div className="dubbing-speed-control__scale"><span>Chậm hơn</span><span>Tự nhiên</span><span>Nhanh hơn</span></div>
        </label>
        <div className="voice-timeline-policy">
          <Gauge size={17} />
          <div>
            <strong>Khớp timeline an toàn</strong>
            <small>
              {settings.phraseSynthesisEnabled ? 'Tạo giọng liền mạch theo cụm thoại' : 'Tạo riêng từng cue'} ·{' '}
              {settings.trimSilenceEnabled ? 'tự cắt im lặng đầu/cuối' : 'giữ nguyên WAV'} · tận dụng tối đa{' '}
              {(settings.timelineMaximumBorrowMilliseconds / 1000).toFixed(1)} giây khoảng trống · ưu tiên không quá{' '}
              {settings.timelinePreferredTempo.toFixed(2)}x.
            </small>
          </div>
          <span>Không làm chậm</span>
        </div>
      </SectionCard>

      <div className="dubbing-settings__tip">
        <CheckCircle2 size={16} />
        <div>
          <strong>{isDirty ? 'Có thay đổi chưa lưu' : 'Thiết lập đã được lưu'}</strong>
          <p>Chọn “Lưu phân vai” trước khi tạo giọng để áp dụng lựa chọn mới cho video.</p>
        </div>
      </div>
      <div className="dubbing-settings__save-row">
        <span>{assignedCount} speaker dùng giọng riêng · tốc độ {speed > 0 ? `+${speed}` : speed}</span>
        <button
          type="button"
          className="voice-save-button"
          disabled={busy || !defaultVoiceId || !isDirty}
          onClick={() => onSave(defaultVoiceId, normalizeSpeakerVoiceIds(speakerVoiceIds), speed)}
        >
          <CheckCircle2 size={14} />
          {isDirty ? 'Lưu phân vai' : 'Đã lưu'}
        </button>
      </div>
    </div>
  )
}

const terminalStates = ['completed', 'cancelled']

const formatTokenCount = (value: number) => new Intl.NumberFormat('vi-VN').format(Math.max(0, value))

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
  const [inputCollapsed, setInputCollapsed] = useState(initialViewState.inputCollapsed ?? false)
  const [translationCollapsed, setTranslationCollapsed] = useState(initialViewState.translationCollapsed ?? false)
  const [removalCollapsed, setRemovalCollapsed] = useState(initialViewState.removalCollapsed ?? false)
  const [styleCollapsed, setStyleCollapsed] = useState(initialViewState.styleCollapsed ?? false)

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
  const sourceLabel = isAudioWorkflow ? 'Âm thanh · Whisper' : 'Chữ trên video · OCR'
  const audioWorkflowStatus = workflowStatusLabel(transcriptionJob, 'Đã có transcript')
  const ocrWorkflowStatus = workflowStatusLabel(ocrJob, 'Đã có kết quả OCR')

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
        <section className="subtitle-input-method" aria-labelledby="subtitle-input-method-title">
          <div className="subtitle-input-method__heading">
            <div>
              <span className="subtitle-input-method__eyebrow">NGUỒN TẠO PHỤ ĐỀ</span>
              <h2 id="subtitle-input-method-title">Chọn cách tạo phụ đề</h2>
              <p>Chọn một trong hai hướng: nghe âm thanh hoặc đọc chữ đã có sẵn trên video.</p>
            </div>
            <span className="subtitle-input-method__current">{sourceLabel}</span>
          </div>

          <div className="subtitle-input-method__options" role="radiogroup" aria-label="Nguồn tạo phụ đề">
            <button
              type="button"
              role="radio"
              aria-checked={isAudioWorkflow}
              className={`subtitle-input-method__option${isAudioWorkflow ? ' is-selected' : ''}`}
              disabled={!canPrepareAudio || jobBusy}
              onClick={() => setSubtitleInputMode('audio')}
              title={!canPrepareAudio ? 'Video không có audio để nhận dạng' : undefined}
            >
              <span className="subtitle-input-method__option-icon"><AudioWaveform size={17} /></span>
              <span className="subtitle-input-method__option-copy">
                <strong>Từ âm thanh</strong>
                <span>Nhận dạng giọng nói</span>
                <small>Nghe audio bằng Whisper để tạo transcript.</small>
                <em>Whisper · Local</em>
                {audioWorkflowStatus ? <span className="subtitle-input-method__option-status">{audioWorkflowStatus}</span> : null}
              </span>
              {isAudioWorkflow ? <CheckCircle2 className="subtitle-input-method__check" size={16} /> : null}
            </button>

            <button
              type="button"
              role="radio"
              aria-checked={isOcrWorkflow}
              className={`subtitle-input-method__option${isOcrWorkflow ? ' is-selected' : ''}`}
              disabled={!canRunOcr || jobBusy}
              onClick={() => setSubtitleInputMode('ocr')}
            >
              <span className="subtitle-input-method__option-icon"><ScanLine size={17} /></span>
              <span className="subtitle-input-method__option-copy">
                <strong>Từ chữ trên video</strong>
                <span>Quét OCR phụ đề cứng</span>
                <small>Đọc chữ trong khung hình bằng PaddleOCR.</small>
                <em>PaddleOCR · Local</em>
                {ocrWorkflowStatus ? <span className="subtitle-input-method__option-status">{ocrWorkflowStatus}</span> : null}
              </span>
              {isOcrWorkflow ? <CheckCircle2 className="subtitle-input-method__check" size={16} /> : null}
            </button>
          </div>

          {!canPrepareAudio && canRunOcr ? (
            <div className="subtitle-input-method__notice" role="status">
              <ScanLine size={14} /> Video không có audio; OCR là lựa chọn phù hợp cho video này.
            </div>
          ) : null}

          <ol className="subtitle-input-steps" aria-label="Các bước tạo phụ đề">
            <li className="is-active" aria-current="step">
              <span>1</span>
              {isAudioWorkflow ? 'Nhận dạng giọng nói' : 'Chọn vùng & quét OCR'}
            </li>
            <li><span>2</span> Dịch sang tiếng Việt</li>
            <li><span>3</span> Kiểu phụ đề Việt</li>
          </ol>
        </section>

        {isAudioWorkflow ? (
          <SectionCard
            title="NHẬN DẠNG GIỌNG NÓI"
            icon={<AudioWaveform size={16} />}
            collapsed={inputCollapsed}
            onToggle={() => setInputCollapsed((value) => !value)}
            badge="BƯỚC 1"
          >
            <OptionPickerField
              label="NGÔN NGỮ GỐC"
              value={sourceLanguageCode}
              disabled={jobBusy}
              helper="Ngôn ngữ dùng cho Whisper và bộ dịch."
              dialogDescription="Ngôn ngữ này được dùng để nhận dạng âm thanh và chọn model dịch phù hợp."
              options={[
                ...(!['auto', 'zh', 'en'].includes(sourceLanguageCode) ? [{
                  value: sourceLanguageCode,
                  label: `Đã phát hiện: ${sourceLanguageCode}`,
                  description: 'Ngôn ngữ này chưa được hỗ trợ dịch trực tiếp.',
                }] : []),
                { value: 'auto', label: 'Tự động phát hiện', description: 'Để Whisper tự nhận biết ngôn ngữ trong audio.', badge: 'KHUYẾN NGHỊ' },
                { value: 'zh', label: 'Tiếng Trung', description: 'Phù hợp với video tiếng Trung.' },
                { value: 'en', label: 'Tiếng Anh', description: 'Phù hợp với video tiếng Anh.' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                value,
                ocrLanguageCode,
                ocrProcessingProfile,
              )}
            />

            <div className="field-group">
              <span className="field-label">MÔ HÌNH NHẬN DẠNG</span>
              <div className="option-picker-static">
                <span>Whisper Base</span>
                <em>LOCAL · KHUYẾN NGHỊ</em>
              </div>
              <span className="field-helper">Whisper Base chạy hoàn toàn trên máy.</span>
            </div>
          </SectionCard>
        ) : (
          <SectionCard
            title="QUÉT OCR PHỤ ĐỀ CỨNG"
            icon={<ScanLine size={16} />}
            collapsed={inputCollapsed}
            onToggle={() => setInputCollapsed((value) => !value)}
            badge="BƯỚC 1–2"
          >
            <OptionPickerField
              label="NGÔN NGỮ GỐC"
              value={sourceLanguageCode}
              disabled={jobBusy}
              helper="Ngôn ngữ dùng cho OCR và bộ dịch."
              dialogDescription="Ngôn ngữ gốc giúp OCR và bộ dịch hiểu đúng nội dung của video."
              options={[
                ...(!['auto', 'zh', 'en'].includes(sourceLanguageCode) ? [{
                  value: sourceLanguageCode,
                  label: `Đã phát hiện: ${sourceLanguageCode}`,
                  description: 'Ngôn ngữ này chưa được hỗ trợ dịch trực tiếp.',
                }] : []),
                { value: 'auto', label: 'Tự động phát hiện', description: 'Dùng ngôn ngữ OCR đã chọn để xử lý.', badge: 'KHUYẾN NGHỊ' },
                { value: 'zh', label: 'Tiếng Trung', description: 'Phù hợp với phụ đề cứng tiếng Trung.' },
                { value: 'en', label: 'Tiếng Anh', description: 'Phù hợp với phụ đề cứng tiếng Anh.' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                value,
                ocrLanguageCode,
                ocrProcessingProfile,
              )}
            />

            <div className="ocr-region-setting">
              <div>
                <span><ScanLine size={16} /> VÙNG QUÉT OCR</span>
                <strong>
                  X {Math.round(ocrRegion.x * 100)}% · Y {Math.round(ocrRegion.y * 100)}% ·{' '}
                  {Math.round(ocrRegion.width * 100)}% × {Math.round(ocrRegion.height * 100)}%
                </strong>
                <small>Chỉ vùng nằm trong khung này được gửi vào PaddleOCR.</small>
              </div>
              <button
                type="button"
                disabled={!canRunOcr || jobBusy}
                onClick={onSelectOcrRegion}
              >
                Chọn vùng trên video
              </button>
            </div>

            <OptionPickerField
              label="NGÔN NGỮ OCR"
              value={ocrLanguageCode}
              disabled={jobBusy}
              helper="Tự động sẽ dùng ngôn ngữ gốc đã chọn ở trên."
              dialogDescription="Chọn ngôn ngữ chữ xuất hiện trong vùng quét phụ đề cứng."
              options={[
                { value: 'auto', label: 'Theo ngôn ngữ gốc', description: 'Tự động đồng bộ với lựa chọn ngôn ngữ gốc.', badge: 'KHUYẾN NGHỊ' },
                { value: 'zh', label: 'Tiếng Trung', description: 'PaddleOCR V5 cho chữ Trung.' },
                { value: 'en', label: 'Tiếng Anh', description: 'PaddleOCR V5 cho chữ Anh.' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                sourceLanguageCode,
                value,
                ocrProcessingProfile,
              )}
            />

            <OptionPickerField
              label="TỐC ĐỘ OCR"
              value={ocrProcessingProfile}
              disabled={jobBusy}
              helper="Chỉ gọi PaddleOCR khi nội dung chữ thay đổi; chế độ chính xác quét mốc thời gian dày hơn."
              dialogDescription="Chọn mức cân bằng giữa thời gian quét và độ chi tiết của mốc phụ đề."
              options={[
                { value: 'FAST', label: 'Nhanh', description: 'Phù hợp với video dài hoặc cần xem kết quả nhanh.', badge: 'VIDEO DÀI' },
                { value: 'BALANCED', label: 'Cân bằng', description: 'Cân bằng giữa tốc độ và độ chính xác.', badge: 'KHUYẾN NGHỊ' },
                { value: 'ACCURATE', label: 'Chính xác', description: 'Quét dày mốc thời gian, phù hợp phụ đề ngắn.' },
              ]}
              onChange={(value) => onLanguageSettingsChange(
                sourceLanguageCode,
                ocrLanguageCode,
                value,
              )}
            />
          </SectionCard>
        )}

        <SectionCard
          title="DỊCH SANG TIẾNG VIỆT"
          icon={<Languages size={16} />}
          collapsed={translationCollapsed}
          onToggle={() => setTranslationCollapsed((value) => !value)}
          badge={isOcrWorkflow ? 'BƯỚC 3' : 'BƯỚC 2'}
        >
          <TranslationSettingsEditor
            settings={translationSettings}
            sourceLanguageCode={sourceLanguageCode}
            subtitleCount={subtitleCount}
            disabled={jobBusy}
            onSave={onTranslationSettingsChange}
          />

          <div className="panel-tip">
            <Sparkles size={16} />
            <div>
              <strong>Dịch theo cảnh, giữ đúng từng cue</strong>
              <p>Cloud dùng câu trước/sau, glossary và bản dịch đã duyệt; local vẫn là chế độ riêng tư.</p>
            </div>
          </div>
        </SectionCard>

        <SectionCard
          title="KIỂU PHỤ ĐỀ VIỆT"
          icon={<Type size={16} />}
          collapsed={styleCollapsed}
          onToggle={() => setStyleCollapsed((value) => !value)}
          badge="TÙY CHỈNH"
        >
          <SubtitleStyleEditor
            style={subtitleStyle}
            disabled={jobBusy}
            onChange={onSubtitleStyleChange}
          />
          <div className="panel-tip panel-tip--subtitle-style">
            <Type size={16} />
            <div>
              <strong>Có thể kéo chữ ngay trên preview</strong>
              <p>Phím mũi tên di chuyển chính xác; Shift cộng phím mũi tên để di chuyển nhanh hơn.</p>
            </div>
          </div>
        </SectionCard>

        <SectionCard
          title="XÓA PHỤ ĐỀ GỐC"
          icon={<Eraser size={16} />}
          collapsed={removalCollapsed}
          onToggle={() => setRemovalCollapsed((value) => !value)}
          badge="XUẤT VIDEO"
        >
          <Toggle
            checked={subtitleRemoval.enabled}
            disabled={jobBusy}
            label="Che phụ đề Trung đã dính vào video"
            description="Áp dụng trên preview và khi xuất; video nguồn không bị thay đổi"
            icon={<Eraser size={17} />}
            onChange={(enabled) => {
              const regions = getSubtitleRemovalRegions(subtitleRemoval)
              onSubtitleRemovalChange(withSubtitleRemovalRegions(
                { ...subtitleRemoval, enabled },
                enabled && regions.length === 0
                  ? [createSubtitleRemovalRegion(0)]
                  : regions,
              ))
            }}
          />

          <OptionPickerField
            label="KIỂU XỬ LÝ"
            value={subtitleRemoval.mode}
            disabled={!subtitleRemoval.enabled || jobBusy}
            helper="Làm mờ phù hợp nền chuyển động; nền tối che chữ mạnh hơn"
            dialogDescription="Chọn cách che phụ đề gốc khi preview và xuất video."
            options={[
              { value: 'blur', label: 'Làm mờ vùng phụ đề', description: 'Hòa trộn với nền chuyển động, tự nhiên hơn.', badge: 'KHUYẾN NGHỊ' },
              { value: 'cover', label: 'Che mềm hòa trộn', description: 'Giữ độ che ổn định hơn trên nền phức tạp.', badge: 'TỰ NHIÊN' },
            ]}
            onChange={(value) => onSubtitleRemovalChange({
              ...subtitleRemoval,
              mode: value as SubtitleRemovalSettings['mode'],
            })}
          />

          <div className="subtitle-removal-summary">
            <div>
              <strong>Vùng xử lý trên preview</strong>
              <span>
                X {Math.round(subtitleRemoval.x * 100)}% · Y {Math.round(subtitleRemoval.y * 100)}% ·{' '}
                {Math.round(subtitleRemoval.width * 100)}×{Math.round(subtitleRemoval.height * 100)}%
              </span>
            </div>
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
          </div>

          <div className="subtitle-removal-regions">
            <div className="subtitle-removal-regions__heading">
              <div>
                <strong>{removalRegions.length} vùng che</strong>
                <span>Tối đa {maxSubtitleRemovalRegions} vùng trên một video</span>
              </div>
              <button
                type="button"
                className="subtitle-removal-add"
                disabled={jobBusy || removalRegions.length >= maxSubtitleRemovalRegions}
                onClick={addRemovalRegion}
              >
                <Plus size={14} />
                Thêm vùng che
              </button>
            </div>
            <div className="subtitle-removal-region-list">
              {removalRegions.map((region, index) => (
                <div className="subtitle-removal-region-item" key={region.id}>
                  <span className="subtitle-removal-region-index">{index + 1}</span>
                  <span className="subtitle-removal-region-size">
                    X {Math.round(region.x * 100)} · Y {Math.round(region.y * 100)} ·{' '}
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

          <div className="panel-tip panel-tip--removal">
            <ScanLine size={16} />
            <div>
              <strong>Kéo khung xanh ngay trên video</strong>
              <p>Đặt khung phủ hết chữ Trung và phần viền đen, không cần bao phủ phụ đề Việt.</p>
            </div>
          </div>
        </SectionCard>

        <div className="panel-tip">
          <Sparkles size={16} />
          <div>
            <strong>Mẹo chất lượng</strong>
            <p>Duyệt transcript trước khi tạo giọng để hạn chế sai tên riêng.</p>
          </div>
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

      {mode === 'subtitle' ? <footer className="panel-footer processing-footer">
        {modelDownloadPercent !== null ? (
          <div className="processing-footer__status" aria-live="polite">
            <LoaderCircle className="spin" size={17} />
            <div>
              <strong>Đang chuẩn bị AI local</strong>
              <span>{Math.round(modelDownloadPercent)}% · tải và kiểm tra gói local</span>
            </div>
          </div>
        ) : displayJob ? (
          <div className="processing-footer__status" aria-live="polite">
            <span className={`job-state-dot job-state-dot--${displayJob.status}`} />
            <div>
              <strong>{jobTitle()}</strong>
              <span title={displayJob.errorMessage ?? undefined}>
                {displayJob.status === 'failed' && displayJob.errorCode
                  ? `${displayJob.errorCode} · ${displayJob.errorMessage ?? 'Không có mô tả lỗi'}`
                  : `${Math.round(displayJob.progressPercent)}% · ${displayJob.currentStep ?? displayJob.jobType}`}
              </span>
              {displayJob.progressMessage && displayJob.status !== 'failed' ? (
                <span title={displayJob.progressMessage}>{displayJob.progressMessage}</span>
              ) : null}
              {displayJob.translationMetrics && displayJob.jobType === 'TRANSLATE_CLOUD' ? (
                <span>
                  {formatTokenCount(displayJob.translationMetrics.inputTokens + displayJob.translationMetrics.outputTokens)} token
                  {' · '}{displayJob.translationMetrics.apiRequests} request
                  {displayJob.translationMetrics.cacheHitScenes > 0
                    ? ` · ${displayJob.translationMetrics.cacheHitScenes} cache hit`
                    : ''}
                  {displayJob.translationMetrics.autoRepairedCues > 0
                    ? ` · sửa ${displayJob.translationMetrics.autoRepairedCues} cue`
                    : ''}
                  {displayJob.translationMetrics.skippedCues > 0
                    ? ` · chú ý ${displayJob.translationMetrics.skippedCues} cue`
                    : ''}
                </span>
              ) : null}
              {displayJob.voiceMetrics && displayJob.jobType.startsWith('SYNTHESIZE_VOICE_') ? (
                <span>
                  {displayJob.jobType === 'SYNTHESIZE_VOICE_CLOUD'
                    ? `${formatTokenCount(displayJob.voiceMetrics.submittedCharacters)} ký tự đã gửi · ${displayJob.voiceMetrics.apiRequests} request · `
                    : ''}
                  {displayJob.voiceMetrics.completedCues}/{displayJob.voiceMetrics.totalCues} cue
                  {displayJob.voiceMetrics.cacheHitCues > 0
                    ? ` · ${displayJob.voiceMetrics.cacheHitCues} cache hit`
                    : ''}
                  {(displayJob.voiceMetrics.timingWarningCues ?? 0) > 0
                    ? ` · cảnh báo thời lượng ${displayJob.voiceMetrics.timingWarningCues}`
                    : ''}
                </span>
              ) : null}
              {displayJob.recognitionMetrics && displayJob.status === 'completed' ? (
                <span>
                  {(displayJob.recognitionMetrics.elapsedSeconds / 60).toFixed(1)} phút xử lý
                  {' · '}{displayJob.recognitionMetrics.realtimeFactor > 0
                    ? `${(1 / displayJob.recognitionMetrics.realtimeFactor).toFixed(1)}x thời gian thực`
                    : 'đã hoàn tất'}
                  {displayJob.recognitionMetrics.reusedFrames > 0
                    ? ` · bỏ qua ${displayJob.recognitionMetrics.reusedFrames} frame trùng`
                    : ''}
                </span>
              ) : null}
            </div>
          </div>
        ) : (
          <div className="processing-footer__status">
            <span className="job-state-dot" />
            <div>
              <strong>{isAudioWorkflow ? 'Chưa tạo phụ đề từ âm thanh' : 'Chưa quét phụ đề bằng OCR'}</strong>
              <span>{isAudioWorkflow ? 'Whisper chạy local; model chỉ tải một lần' : 'Chọn vùng chữ rồi quét bằng PaddleOCR local'}</span>
            </div>
          </div>
        )}

        <div className="processing-footer__actions">
          {canStart ? (
            <button
              type="button"
              className="prepare-audio-button"
              disabled={isAudioWorkflow ? !canPrepareAudio || jobBusy : !canRunOcr || jobBusy}
              onClick={isAudioWorkflow ? onTranscribe : onOcr}
              title={isAudioWorkflow ? 'Tạo phụ đề từ âm thanh bằng Whisper local' : 'Chọn vùng, xem thử và bắt đầu quét OCR'}
            >
              {jobBusy ? <LoaderCircle className="spin" size={15} /> : isAudioWorkflow ? <AudioWaveform size={15} /> : <ScanLine size={15} />}
              {isAudioWorkflow ? 'Tạo phụ đề từ âm thanh' : 'Thiết lập OCR'}
            </button>
          ) : null}
          {!audioJob || terminalStates.includes(audioJob.status) ? (
            <button
              type="button"
              title="Chỉ chuẩn hóa audio WAV 16 kHz"
              aria-label="Chuẩn hóa audio nguồn"
              disabled={!canPrepareAudio || jobBusy}
              onClick={onPrepareAudio}
            >
              {audioJob?.status === 'completed' ? <CheckCircle2 size={15} /> : <Play size={15} />}
            </button>
          ) : null}
          {displayJob?.status === 'running' ? (
            <>
              <button type="button" title="Tạm dừng" aria-label="Tạm dừng công việc" disabled={jobBusy} onClick={() => onPauseJob(displayJob.jobId)}><Pause size={15} /></button>
              <button type="button" title="Hủy" aria-label="Hủy công việc" disabled={jobBusy} onClick={() => onCancelJob(displayJob.jobId)}><Square size={14} /></button>
            </>
          ) : null}
          {displayJob && ['paused', 'interrupted'].includes(displayJob.status) ? (
            <>
              <button type="button" className="prepare-audio-button" disabled={jobBusy} onClick={() => onResumeJob(displayJob.jobId)}><Play size={15} /> Tiếp tục</button>
              <button type="button" title="Hủy" aria-label="Hủy công việc" disabled={jobBusy} onClick={() => onCancelJob(displayJob.jobId)}><Square size={14} /></button>
            </>
          ) : null}
          {displayJob?.status === 'failed' && !['VOICE_TIMING_REVIEW_REQUIRED', 'VOICE_DURATION_INVALID'].includes(displayJob.errorCode ?? '') ? (
            <button type="button" className="prepare-audio-button" disabled={jobBusy} onClick={() => onRetryJob(displayJob.jobId)}><RotateCcw size={15} /> Thử lại</button>
          ) : null}
          {displayJob?.status === 'failed' && ['VOICE_TIMING_REVIEW_REQUIRED', 'VOICE_DURATION_INVALID'].includes(displayJob.errorCode ?? '') ? (
            <span className="voice-review-required-action">Sửa các câu được đánh dấu rồi tạo giọng lại</span>
          ) : null}
        </div>
      </footer> : (
        <footer className="panel-footer dubbing-panel-footer">
          <div className="processing-footer__status">
            <span className="job-state-dot job-state-dot--completed" />
            <div>
              <strong>Thiết lập giọng đọc</strong>
              <span>{subtitleSpeakers.length} speaker · bấm “Lưu phân vai” để áp dụng</span>
            </div>
          </div>
          <span className="dubbing-panel-footer__hint">Mở Kho giọng để quản lý model và API key</span>
        </footer>
      )}
    </aside>
  )
}
