import { useEffect, useMemo, useState } from 'react'
import {
  AlertTriangle,
  AudioLines,
  Check,
  CheckCircle2,
  Cloud,
  Download,
  FolderOpen,
  Gauge,
  HardDrive,
  KeyRound,
  RefreshCw,
  Trash2,
  Users,
} from 'lucide-react'
import type { AiStorageInfo, SubtitleSegment, VoiceInfo, VoiceSettingsInfo } from '../types'
import { OptionPickerField } from './Ui'

type VoiceWorkspaceProps = {
  mode: 'voice' | 'library'
  settings: VoiceSettingsInfo | null
  segments: SubtitleSegment[]
  busy: boolean
  downloadPercent: number | null
  downloadMessage: string | null
  storage: AiStorageInfo | null
  onSave: (defaultVoiceId: string, speakerVoiceIds: Record<string, string>, speed: number) => void
  onSaveFptCredential: (apiKey?: string, clearApiKey?: boolean) => void
  onInstall: (voiceId: string) => void
  onSynthesize: () => void
  onSelectStorage: () => void
  onResumeStorage: (destinationPath: string) => void
  onDiscardPendingStorage: () => void
}

function formatEngineLabel(engine: string) {
  const normalized = engine.trim().toLowerCase()
  if (normalized === 'piper') return 'Piper'
  if (normalized === 'vieneu') return 'VieNeu'
  if (normalized === 'fpt') return 'FPT.AI'
  return engine.toUpperCase()
}

function formatVoiceRegion(region: string) {
  const trimmed = region.trim()
  if (!trimmed) return ''
  if (trimmed === 'Bắc' || trimmed === 'Trung' || trimmed === 'Nam') {
    return `Miền ${trimmed}`
  }
  return trimmed
}

function formatVoiceMeta(voice: VoiceInfo) {
  return [voice.gender?.trim(), formatVoiceRegion(voice.region ?? ''), voice.style?.trim()]
    .filter(Boolean)
    .join(' · ')
}

function formatVoiceVersionTooltip(voice: VoiceInfo) {
  const version = voice.modelVersion?.trim()
  const formattedVersion = version
    ? (version.toLowerCase().startsWith('v') ? version : `v${version}`)
    : ''
  return [formattedVersion, voice.license?.trim()].filter(Boolean).join(' · ')
}

export function VoiceWorkspace({
  mode,
  settings,
  segments,
  busy,
  downloadPercent,
  downloadMessage,
  storage,
  onSave,
  onSaveFptCredential,
  onInstall,
  onSynthesize,
  onSelectStorage,
  onResumeStorage,
  onDiscardPendingStorage,
}: VoiceWorkspaceProps) {
  const [defaultVoiceId, setDefaultVoiceId] = useState('')
  const [speakerVoiceIds, setSpeakerVoiceIds] = useState<Record<string, string>>({})
  const [speed, setSpeed] = useState(0)
  const [fptApiKey, setFptApiKey] = useState('')

  useEffect(() => {
    setDefaultVoiceId(settings?.defaultVoiceId ?? '')
    setSpeakerVoiceIds(settings?.speakerVoiceIds ?? {})
    setSpeed(settings?.speed ?? 0)
    setFptApiKey('')
  }, [settings])

  const speakers = useMemo(() => Array.from(new Set(
    segments.map((segment) => segment.speaker?.trim()).filter((value): value is string => Boolean(value)),
  )).sort((left, right) => left.localeCompare(right, 'vi')), [segments])

  if (!settings) {
    return (
      <main id="editor-workspace" className="voice-workspace voice-workspace--empty">
        <AudioLines size={34} />
        <strong>Chưa có dự án đang mở</strong>
        <p>Hãy tạo hoặc mở một dự án để cấu hình giọng đọc local hoặc FPT.AI.</p>
      </main>
    )
  }

  const selectedVoice = settings.voices.find((voice) => voice.voiceId === defaultVoiceId)
  const clampedDownloadPercent = downloadPercent !== null
    ? Math.max(0, Math.min(100, Math.round(downloadPercent)))
    : null

  return (
    <main
      id="editor-workspace"
      className={`voice-workspace ${mode === 'library' ? 'voice-workspace--library' : 'voice-workspace--voice'}`}
    >
      <div className="voice-workspace__inner">
        {mode === 'voice' ? (
          <header className="voice-workspace__header">
            <h1>Phân vai giọng đọc</h1>
            <button
              type="button"
              className="voice-primary-action"
              disabled={busy || segments.every((segment) => !segment.translated.trim())}
              onClick={onSynthesize}
            >
              <AudioLines size={16} /> Tạo giọng còn thiếu
            </button>
          </header>
        ) : null}

        {storage ? (
          <section className="voice-storage-panel" aria-label="Vị trí lưu AI local">
            <div className="voice-storage-panel__brand">
              <span className="voice-storage-panel__icon" aria-hidden="true">
                <HardDrive size={15} />
              </span>
              <strong>Vị trí lưu AI local</strong>
            </div>

            <div className="voice-storage-panel__content">
              <div className="voice-storage-panel__details">
                <code className="voice-storage-panel__path" title={storage.rootPath}>
                  {storage.rootPath}
                </code>
                <span className="voice-storage-panel__free">
                  {(storage.freeBytes / (1024 ** 3)).toFixed(1)} GB trống
                </span>
                {storage.usesLegacyLocation ? (
                  <span className="voice-storage-panel__warn">
                    <AlertTriangle size={12} aria-hidden="true" />
                    Nên chuyển khỏi ổ hệ thống
                  </span>
                ) : null}
              </div>

              {storage.pendingMigrationPath ? (
                <p className="voice-storage-panel__pending" title={storage.pendingMigrationPath}>
                  Migration sang <code>{storage.pendingMigrationPath}</code> còn dang dở.
                </p>
              ) : null}
            </div>

            <div className="voice-storage-panel__actions">
              {storage.pendingMigrationPath ? (
                <>
                  <button
                    type="button"
                    className="voice-storage-panel__btn is-recommended"
                    disabled={busy}
                    onClick={() => onResumeStorage(storage.pendingMigrationPath!)}
                  >
                    <RefreshCw size={13} />
                    <span>Tiếp tục</span>
                  </button>
                  <button
                    type="button"
                    className="voice-storage-panel__btn is-danger"
                    disabled={busy}
                    onClick={onDiscardPendingStorage}
                  >
                    <Trash2 size={13} />
                    <span>Bỏ bản tạm</span>
                  </button>
                </>
              ) : (
                <button
                  type="button"
                  className={storage.usesLegacyLocation
                    ? 'voice-storage-panel__btn is-recommended'
                    : 'voice-storage-panel__btn'}
                  disabled={busy}
                  onClick={onSelectStorage}
                >
                  <FolderOpen size={14} />
                  <span>Chọn thư mục</span>
                </button>
              )}
            </div>
          </section>
        ) : null}

        {mode === 'voice' ? (
          <section className="voice-assignment-panel">
            <div className="voice-section-title">
              <HardDrive size={17} />
              <div>
                <strong>Giọng mặc định</strong>
                <small>Dùng cho các câu chưa được phân vai.</small>
              </div>
            </div>
            <div className="voice-field">
              <OptionPickerField
                label="Giọng của dự án"
                value={defaultVoiceId}
                disabled={busy}
                dialogTitle="Chọn giọng mặc định"
                dialogDescription="Giọng này sẽ dùng cho các câu chưa được phân vai riêng."
                searchable={settings.voices.length > 8}
                searchPlaceholder="Tìm giọng mặc định..."
                options={settings.voices.map((voice) => ({
                  value: voice.voiceId,
                  label: voice.displayName,
                  description: `${voice.gender} · ${formatVoiceRegion(voice.region)}`,
                  meta: voice.style,
                  badge: voice.isCloud ? 'CLOUD' : 'LOCAL',
                }))}
                onChange={setDefaultVoiceId}
              />
              {selectedVoice?.requiresInstall && !selectedVoice.installed ? (
                <small className="voice-install-note">
                  {selectedVoice.installState === 'REPAIR_REQUIRED'
                    ? 'Bộ giọng đã có dữ liệu nhưng cần được kiểm tra và sửa cài đặt.'
                    : 'Giọng này sẽ cần cài model trước lần tạo đầu tiên.'}
                </small>
              ) : null}
              {selectedVoice?.isCloud ? (
                <small className="voice-install-note">Giọng online dùng API key FPT.AI và không tải model về máy.</small>
              ) : null}
            </div>

            <div className="voice-timeline-policy">
              <Gauge size={17} />
              <div>
                <strong>Khớp timeline an toàn</strong>
                <small>
                  {settings.phraseSynthesisEnabled ? 'Tạo giọng liền mạch theo cụm thoại' : 'Tạo riêng từng cue'} ·{' '}
                  {settings.trimSilenceEnabled ? 'tự cắt im lặng đầu/cuối' : 'giữ nguyên WAV'} · tận dụng tối đa{' '}
                  {(settings.timelineMaximumBorrowMilliseconds / 1000).toFixed(1)} giây khoảng trống · ưu tiên không quá{' '}
                  {settings.timelinePreferredTempo.toFixed(2)}x · giới hạn {settings.timelineMaximumTempo.toFixed(2)}x.
                </small>
              </div>
              <span>Không làm chậm</span>
            </div>

            {selectedVoice?.isCloud ? (
              <div className="voice-workspace-cloud-settings">
                <label className="voice-field">
                  <span><KeyRound size={14} /> API key FPT.AI</span>
                  <input
                    type="password"
                    autoComplete="off"
                    value={fptApiKey}
                    disabled={busy}
                    placeholder={settings.fptApiKeyConfigured ? 'Đã lưu an toàn · nhập để thay thế' : 'Nhập key từ console.fpt.ai'}
                    onChange={(event) => setFptApiKey(event.target.value)}
                  />
                  <small>Key được mã hóa theo tài khoản Windows, không ghi vào project.</small>
                </label>
                <label className="voice-field voice-field--speed">
                  <span><Gauge size={14} /> Tốc độ giọng TTS FPT.AI: {speed > 0 ? `+${speed}` : speed}</span>
                  <input
                    type="range"
                    min={-3}
                    max={3}
                    step={1}
                    value={speed}
                    disabled={busy}
                    onChange={(event) => setSpeed(Number(event.target.value))}
                  />
                </label>
                <div className="voice-workspace-cloud-settings__actions">
                  <button
                    type="button"
                    disabled={busy || !fptApiKey.trim()}
                    onClick={() => onSaveFptCredential(fptApiKey.trim())}
                  >
                    Lưu API key
                  </button>
                  {settings.fptApiKeyConfigured ? (
                    <button type="button" className="is-secondary" disabled={busy} onClick={() => onSaveFptCredential(undefined, true)}>
                      <Trash2 size={13} /> Xóa key đã lưu
                    </button>
                  ) : null}
                </div>
              </div>
            ) : null}

            <div className="voice-section-title voice-section-title--spaced">
              <Users size={17} />
              <div>
                <strong>Giọng theo nhân vật</strong>
                <small>Mỗi speaker có thể dùng một giọng khác nhau.</small>
              </div>
            </div>
            {speakers.length ? (
              <div className="speaker-voice-list">
                {speakers.map((speaker) => (
                  <div key={speaker} className="speaker-voice-row">
                    <span>{speaker}</span>
                    <OptionPickerField
                      label={`Giọng của ${speaker}`}
                      value={speakerVoiceIds[speaker] ?? ''}
                      disabled={busy}
                      dialogTitle={`Chọn giọng cho ${speaker}`}
                      dialogDescription="Giọng này áp dụng cho tất cả câu của speaker khi chưa có giọng riêng."
                      searchable={settings.voices.length > 8}
                      searchPlaceholder="Tìm giọng theo speaker..."
                      options={[
                        { value: '', label: 'Theo giọng mặc định', description: 'Dùng giọng mặc định của dự án.', badge: 'MẶC ĐỊNH' },
                        ...settings.voices.map((voice) => ({
                          value: voice.voiceId,
                          label: voice.displayName,
                          description: `${voice.gender} · ${formatVoiceRegion(voice.region)}`,
                          meta: voice.style,
                          badge: voice.isCloud ? 'CLOUD' : 'LOCAL',
                        })),
                      ]}
                      onChange={(value) => setSpeakerVoiceIds((current) => ({
                        ...current,
                        [speaker]: value,
                      }))}
                    />
                  </div>
                ))}
              </div>
            ) : <p className="voice-empty-note">Chưa có speaker trong danh sách phụ đề.</p>}

            <button
              type="button"
              className="voice-save-button"
              disabled={busy || !defaultVoiceId}
              onClick={() => onSave(
                defaultVoiceId,
                Object.fromEntries(Object.entries(speakerVoiceIds).filter(([, voiceId]) => voiceId)),
                speed,
              )}
            >
              Lưu phân vai
            </button>
          </section>
        ) : null}

        <section className="voice-library" aria-label="Danh sách giọng đọc">
          {mode === 'voice' ? (
            <div className="voice-library__heading">
              <h2>Kho giọng</h2>
            </div>
          ) : null}

          {clampedDownloadPercent !== null ? (
            <div className="voice-download-progress" aria-live="polite">
              <div className="voice-download-progress__top">
                <span>{downloadMessage ?? 'Đang tải model giọng đọc...'}</span>
                <strong>{clampedDownloadPercent}%</strong>
              </div>
              <div
                className="voice-download-progress__track"
                role="progressbar"
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={clampedDownloadPercent}
              >
                <span style={{ width: `${clampedDownloadPercent}%` }} />
              </div>
            </div>
          ) : null}

          <div className="voice-card-grid">
            {settings.voices.map((voice) => {
              const isDefault = defaultVoiceId === voice.voiceId
              const needsInstall = voice.requiresInstall && !voice.installed
              const needsRepair = voice.installState === 'REPAIR_REQUIRED'
              const statusTone = voice.isCloud
                ? 'is-online'
                : voice.installed
                  ? 'is-ready'
                  : needsRepair
                    ? 'is-warning'
                    : 'is-missing'
              const versionTooltip = formatVoiceVersionTooltip(voice)

              return (
                <article
                  key={voice.voiceId}
                  className={`voice-card ${isDefault ? 'is-default' : ''}`}
                >
                  <div className="voice-card__top">
                    <span
                      className={`voice-engine voice-engine--${voice.engine}`}
                      title={versionTooltip || undefined}
                    >
                      {formatEngineLabel(voice.engine)}
                    </span>
                    <span className={`voice-ready ${statusTone}`}>
                      {voice.isCloud ? (
                        <Cloud size={12} aria-hidden="true" />
                      ) : voice.installed ? (
                        <CheckCircle2 size={12} aria-hidden="true" />
                      ) : needsRepair ? (
                        <RefreshCw size={12} aria-hidden="true" />
                      ) : (
                        <span className="voice-ready__dot" aria-hidden="true" />
                      )}
                      {voice.isCloud
                        ? 'Online'
                        : voice.installed
                          ? 'Đã cài'
                          : needsRepair
                            ? 'Cần sửa'
                            : 'Chưa cài'}
                    </span>
                  </div>

                  <div className="voice-card__body">
                    <strong>{voice.displayName}</strong>
                    <p>{formatVoiceMeta(voice)}</p>
                  </div>

                  <div className="voice-card__actions">
                    <button
                      type="button"
                      className={`voice-card__btn voice-card__btn--default ${isDefault ? 'is-selected' : ''}`}
                      disabled={busy}
                      onClick={() => {
                        if (mode === 'library') {
                          onSave(
                            voice.voiceId,
                            Object.fromEntries(Object.entries(speakerVoiceIds).filter(([, voiceId]) => voiceId)),
                            speed,
                          )
                        } else {
                          setDefaultVoiceId(voice.voiceId)
                        }
                      }}
                    >
                      {isDefault ? <Check size={13} aria-hidden="true" /> : null}
                      <span>{isDefault ? 'Đang mặc định' : 'Dùng mặc định'}</span>
                    </button>
                    {needsInstall ? (
                      <button
                        type="button"
                        className={`voice-card__btn voice-card__btn--install ${needsRepair ? 'is-repair' : ''}`}
                        disabled={busy}
                        onClick={() => onInstall(voice.voiceId)}
                      >
                        {needsRepair ? (
                          <>
                            <RefreshCw size={12.5} aria-hidden="true" />
                            <span>Sửa cài đặt</span>
                          </>
                        ) : (
                          <>
                            <Download size={12.5} aria-hidden="true" />
                            <span>Cài model</span>
                          </>
                        )}
                      </button>
                    ) : null}
                  </div>
                </article>
              )
            })}
          </div>
        </section>
      </div>
    </main>
  )
}
