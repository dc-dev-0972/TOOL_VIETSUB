import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type {
  CSSProperties,
  KeyboardEvent as ReactKeyboardEvent,
  PointerEvent as ReactPointerEvent,
} from 'react'
import { CheckCircle2, Download, Info, ShieldCheck, TriangleAlert, X } from 'lucide-react'
import { AccountView } from './components/AccountView'
import { AiStorageDialog, type AiStorageSelection } from './components/AiStorageDialog'
import { ApiErrorDialog } from './components/ApiErrorDialog'
import { AppUpdateDialog } from './components/AppUpdateDialog'
import { AuthScreen } from './components/AuthScreen'
import { EditorErrorBoundary } from './components/EditorErrorBoundary'
import { DockablePanel, type DockablePanelId } from './components/DockablePanel'
import { FfmpegSetupDialog } from './components/FfmpegSetupDialog'
import { Header } from './components/Header'
import { HomeWorkspace } from './components/HomeWorkspace'
import { ImportProgress } from './components/ImportProgress'
import { ImportVideoDialog } from './components/ImportVideoDialog'
import { OcrRegionSelector } from './components/OcrRegionSelector'
import { PreviewPanel } from './components/PreviewPanel'
import { ProjectDialog } from './components/ProjectDialog'
import { PurchasePaymentModal } from './components/PurchasePaymentModal'
import { SettingsPanel } from './components/SettingsPanel'
import { SubtitlePanel } from './components/SubtitlePanel'
import { Timeline } from './components/Timeline'
import { TranslationRetryDialog } from './components/TranslationRetryDialog'
import { VoiceSelectionDialog } from './components/VoiceSelectionDialog'
import { VoiceWorkspace } from './components/VoiceWorkspace'
import { demoSegments } from './data/mock'
import { fitVerticalEditorLayout } from './lib/editorLayout'
import {
  countHomeFilterMatches,
  filterAndSortHomeProjects,
  type HomeFilter,
  type HomeSort,
  type HomeViewMode,
} from './lib/homeProjects'
import { hasNativeHost, postToHost, subscribeToHost } from './lib/host'
import {
  PROJECT_HOST_UNAVAILABLE_MESSAGE,
  PROJECT_OPERATION_TIMEOUT_MESSAGE,
  ProjectOperationWatchdog,
} from './lib/projectOperation'
import { parseServerUtcTimestamp } from './lib/purchasePolling'
import { defaultSubtitleStyle } from './lib/subtitleStyle'
import {
  applyThemeToDocument,
  broadcastTheme,
  notifyHostTheme,
  persistTheme,
  readSavedTheme,
  subscribeThemeSync,
  type ThemeMode,
} from './lib/theme'
import { defaultOcrRegion, normalizeOcrRegion } from './lib/ocrRegion'
import { getWorkspaceGridLayout } from './lib/workspaceLayout'
import type {
  AppUpdateState,
  AuthState,
  FfmpegInstallProgress,
  FfmpegRuntimeStatus,
  MediaImportState,
  LocalJobInfo,
  OcrPreviewResult,
  OcrRegion,
  ProjectInfo,
  ProjectSummaryInfo,
  PlanCatalogItemInfo,
  PurchaseCheckoutInfo,
  RegistrationChallenge,
  RegistrationState,
  SubtitleRemovalSettings,
  SubtitleSegment,
  SubtitleStyleSettings,
  ToastMessage,
  TranslationSettingsInfo,
  VideoInfo,
  VideoTransformSettings,
  VoiceSettingsInfo,
} from './types'

const timelineDuration = 21
const initialUpdateState: AppUpdateState = {
  status: 'idle',
  currentVersion: '1.0.0',
  latestVersion: null,
  updateAvailable: false,
  mandatory: false,
  progressPercent: 0,
  bytesDownloaded: 0,
  totalBytes: 0,
  releaseNotes: null,
  errorCode: null,
  message: 'Chưa kiểm tra bản cập nhật.',
}
const defaultTranslationSettings: TranslationSettingsInfo = {
  provider: 'local',
  modelId: 'auto',
  qualityMode: 'balanced',
  reviewEnabled: true,
  fallbackToLocal: false,
  projectContext: '',
  characterInstructions: '',
  styleInstructions: 'Tiếng Việt tự nhiên, rõ nghĩa, phù hợp lời thoại và không tự ý thêm thông tin.',
  glossaryText: '',
  translationMemoryCount: 0,
}
const defaultVoiceSettings: VoiceSettingsInfo = {
  defaultVoiceId: 'piper:vi-vn-vais1000',
  speakerVoiceIds: {},
  speed: 0,
  timelineMaximumTempo: 1.2,
  timelinePreferredTempo: 1.12,
  timelineMaximumBorrowMilliseconds: 600,
  trimSilenceEnabled: true,
  phraseSynthesisEnabled: true,
  timelineSlowdownEnabled: false,
  fptApiKeyConfigured: false,
  estimatedCharacters: 0,
  voices: [
    { voiceId: 'piper:vi-vn-vais1000', engine: 'piper', displayName: 'VAIS-1000', gender: 'Nữ', region: 'Việt Nam', style: 'Tự nhiên', modelVersion: 'medium', license: 'MIT', installed: false, isCloud: false, requiresInstall: true, installState: 'MISSING' },
    { voiceId: 'vieneu:minh-duc', engine: 'vieneu', displayName: 'Minh Đức', gender: 'Nam', region: 'Bắc', style: 'Tin tức', modelVersion: '3.2.5', license: 'Apache-2.0', installed: false, isCloud: false, requiresInstall: true, installState: 'MISSING' },
    { voiceId: 'vieneu:truc-ly', engine: 'vieneu', displayName: 'Trúc Ly', gender: 'Nữ', region: 'Bắc', style: 'Tự nhiên', modelVersion: '3.2.5', license: 'Apache-2.0', installed: false, isCloud: false, requiresInstall: true, installState: 'MISSING' },
    { voiceId: 'fpt:banmai', engine: 'fpt', displayName: 'Ban Mai', gender: 'Nữ', region: 'Bắc', style: 'Tự nhiên', modelVersion: 'v5', license: 'FPT.AI Terms', installed: false, isCloud: true, requiresInstall: false, installState: 'ONLINE' },
    { voiceId: 'fpt:leminh', engine: 'fpt', displayName: 'Lê Minh', gender: 'Nam', region: 'Bắc', style: 'Tự nhiên', modelVersion: 'v5', license: 'FPT.AI Terms', installed: false, isCloud: true, requiresInstall: false, installState: 'ONLINE' },
  ],
}
const demoMode = new URLSearchParams(window.location.search).get('demo') === '1'
const authPreviewMode = new URLSearchParams(window.location.search).get('auth')
const workspacePreviewMode = new URLSearchParams(window.location.search).get('workspace')
const initialView = new URLSearchParams(window.location.search).get('view')
const detachedPanelQuery = new URLSearchParams(window.location.search).get('detachedPanel')
const detachedPanelMode = (
  detachedPanelQuery === 'settings'
  || detachedPanelQuery === 'preview'
  || detachedPanelQuery === 'subtitles'
  || detachedPanelQuery === 'timeline'
) ? detachedPanelQuery as DockablePanelId : null
const panelSyncChannelName = 'tool-vietsub:detached-panel-sync:v1'
const layoutStorageKey = 'tool-vietsub:editor-layout:v2'
const homeSortStorageKey = 'tool-vietsub:home-sort:v1'
const homeViewModeStorageKey = 'tool-vietsub:home-view-mode:v1'

function readHomeSort(): HomeSort {
  try {
    const saved = window.localStorage.getItem(homeSortStorageKey)
    if (saved === 'newest' || saved === 'oldest' || saved === 'name' || saved === 'duration') {
      return saved
    }
  } catch {
    // Ignore storage read failures and fall back to default sort.
  }
  return 'newest'
}

function readHomeViewMode(): HomeViewMode {
  try {
    return window.localStorage.getItem(homeViewModeStorageKey) === 'list' ? 'list' : 'grid'
  } catch {
    return 'grid'
  }
}
const resizerSize = 10
const editorVerticalPadding = 20
const minSettingsWidth = 250
const maxSettingsWidth = 520
const minPreviewWidth = 400
const minSubtitleWidth = 280
const maxSubtitleWidth = 560
const minWorkspaceHeight = 290
const minTimelineHeight = 236
const minimumUsableWorkspaceHeight = 120
const minimumUsableTimelineHeight = 120

function mirrorRegionCoordinate(position: number, size: number) {
  return Math.min(Math.max(1 - position - size, 0), Math.max(0, 1 - size))
}

type ResizeTarget = 'settings' | 'subtitles' | 'timeline'

type PanelSyncState = {
  playing: boolean
  currentTime: number
  playbackActive: boolean
  playbackRate: number
  selectedSegmentId: number | null
  timelineFocusRequest: { sequence: number, timeSeconds: number } | null
}

type PanelSyncMessage =
  | { type: 'state:request' }
  | { type: 'state:update', state: PanelSyncState }
  | { type: 'state:change', state: PanelSyncState }

type ApiErrorState = {
  provider: string
  code: string
  message: string
}

const cloudTranslationApiErrorCodes = new Set([
  'TRANSLATION_API_KEY_REQUIRED',
  'TRANSLATION_API_KEY_INVALID',
  'TRANSLATION_API_ACCESS_DENIED',
  'TRANSLATION_BALANCE_EXHAUSTED',
  'TRANSLATION_RATE_LIMITED',
  'TRANSLATION_REQUEST_REJECTED',
  'TRANSLATION_MODEL_UNAVAILABLE',
  'TRANSLATION_REQUEST_TOO_LARGE',
  'TRANSLATION_REQUEST_CANCELLED',
  'TRANSLATION_PROVIDER_ERROR',
  'TRANSLATION_PROVIDER_TIMEOUT',
  'TRANSLATION_PROVIDER_UNAVAILABLE',
  'TRANSLATION_NETWORK_ERROR',
  'TRANSLATION_RESPONSE_TOO_LARGE',
  'TRANSLATION_RESPONSE_INCOMPLETE',
  'TRANSLATION_RESPONSE_INVALID',
  'TRANSLATION_RESULT_INVALID',
  'TRANSLATION_REFUSED',
])

function isCloudTranslationApiError(code: string) {
  return cloudTranslationApiErrorCodes.has(code)
}

function isCloudVoiceApiError(code: string) {
  return code.startsWith('FPT_')
}

function inferTranslationProvider(message: string) {
  const normalizedMessage = message.toLowerCase()
  if (normalizedMessage.includes('groq')) return 'Groq'
  if (normalizedMessage.includes('deepseek')) return 'DeepSeek'
  if (normalizedMessage.includes('gemini')) return 'Gemini'
  if (normalizedMessage.includes('openai')) return 'OpenAI'
  return 'dịch vụ AI cloud'
}

interface LayoutSizes {
  settingsWidth: number
  subtitleWidth: number
  timelineHeight: number
}

type ProjectAudioSettings = Pick<ProjectInfo['settings'],
  | 'originalAudioEnabled'
  | 'originalAudioVolumePercent'
  | 'vietnameseVoiceEnabled'
  | 'vietnameseVoiceVolumePercent'>

type BackgroundMusicSettings = {
  enabled: boolean
  volumePercent: number
  loopEnabled: boolean
  startSeconds: number
  trimStartSeconds: number
  fadeInSeconds: number
  fadeOutSeconds: number
  duckingEnabled: boolean
}

interface LayoutSeparatorProps {
  orientation: 'horizontal' | 'vertical'
  className?: string
  active?: boolean
  label: string
  value: number
  min: number
  max: number
  onPointerDown: (event: ReactPointerEvent<HTMLDivElement>) => void
  onKeyDown: (event: ReactKeyboardEvent<HTMLDivElement>) => void
}

const defaultLayoutSizes: LayoutSizes = {
  settingsWidth: 288,
  subtitleWidth: 332,
  timelineHeight: 268,
}

function clamp(value: number, min: number, max: number) {
  return Math.min(Math.max(value, min), max)
}

function readLayoutSizes(): LayoutSizes {
  try {
    const saved = JSON.parse(window.localStorage.getItem(layoutStorageKey) ?? '{}') as Partial<LayoutSizes>

    return {
      settingsWidth: Number.isFinite(saved.settingsWidth)
        ? clamp(Number(saved.settingsWidth), minSettingsWidth, maxSettingsWidth)
        : defaultLayoutSizes.settingsWidth,
      subtitleWidth: Number.isFinite(saved.subtitleWidth)
        ? clamp(Number(saved.subtitleWidth), minSubtitleWidth, maxSubtitleWidth)
        : defaultLayoutSizes.subtitleWidth,
      timelineHeight: Number.isFinite(saved.timelineHeight)
        ? Math.max(Number(saved.timelineHeight), minTimelineHeight)
        : defaultLayoutSizes.timelineHeight,
    }
  } catch {
    return defaultLayoutSizes
  }
}

function LayoutSeparator({
  orientation,
  className,
  active = true,
  label,
  value,
  min,
  max,
  onPointerDown,
  onKeyDown,
}: LayoutSeparatorProps) {
  if (!active) return null

  return (
    <div
      className={`layout-resizer layout-resizer--${orientation}${className ? ` ${className}` : ''}`}
      role="separator"
      aria-label={label}
      aria-orientation={orientation}
      aria-valuemin={min}
      aria-valuemax={max}
      aria-valuenow={Math.round(value)}
      tabIndex={0}
      title={`${label}. Kéo chuột hoặc dùng phím mũi tên.`}
      onPointerDown={onPointerDown}
      onKeyDown={onKeyDown}
    />
  )
}

const demoVideo: VideoInfo = {
  fileName: 'video-gioi-thieu-san-pham.mp4',
  extension: 'MP4',
  sizeBytes: 128 * 1024 * 1024,
  durationSeconds: timelineDuration,
}

const demoProject: ProjectInfo = {
  projectId: '1f4a634d-33b6-4caa-8fb8-a48cbeccf2cc',
  name: 'Video giới thiệu sản phẩm Nhật Bản',
  status: 'READY',
  needsRecovery: false,
  serverSynchronized: true,
  updatedAtUtc: '2026-08-09T09:20:00Z',
  sourceLanguageCode: 'zh',
  targetLanguageCode: 'vi',
  settings: {
    speechModel: 'whisper-balanced',
    ocrLanguageCode: 'zh',
    ocrRegion: defaultOcrRegion,
    translationModelId: 'opus-mt-zh-vi-official-v2',
    translation: {
      ...defaultTranslationSettings,
      modelId: 'opus-mt-zh-vi-official-v2',
    },
    voice: defaultVoiceSettings,
    originalAudioEnabled: true,
    originalAudioVolumePercent: 85,
    vietnameseVoiceEnabled: true,
    vietnameseVoiceVolumePercent: 100,
    backgroundMusicEnabled: false,
    backgroundMusicVolumePercent: 20,
    backgroundMusicLoopEnabled: true,
    backgroundMusicStartSeconds: 0,
    backgroundMusicTrimStartSeconds: 0,
    backgroundMusicFadeInSeconds: 1,
    backgroundMusicFadeOutSeconds: 2,
    backgroundMusicDuckingEnabled: true,
    vietnameseSubtitlesEnabled: true,
    flipHorizontal: false,
    flipVertical: false,
    removeOriginalSubtitles: false,
    originalSubtitleRemovalMode: 'blur',
    originalSubtitleRegionX: 0.05,
    originalSubtitleRegionY: 0.70,
    originalSubtitleRegionWidth: 0.90,
    originalSubtitleRegionHeight: 0.16,
    subtitleStyle: defaultSubtitleStyle,
  },
  aiStorage: {
    rootPath: 'D:\\TOOL_VIETSUB_AI',
    freeBytes: 47 * 1024 * 1024 * 1024,
    usesLegacyLocation: false,
    recommendedPath: 'D:\\TOOL_VIETSUB_AI',
    pendingMigrationPath: null,
  },
  video: demoVideo,
  voicePlaybackUrl: null,
  voicePlaybackStale: false,
  backgroundMusic: null,
  activeSubtitleTrackId: '49771b22-c611-401e-a50c-c15594d7f25f',
  subtitleTracks: [{
    trackId: '49771b22-c611-401e-a50c-c15594d7f25f',
    displayName: 'Giọng nói · Whisper',
    source: 'WHISPER_LOCAL',
    languageCode: 'zh',
    revision: 1,
    cueCount: demoSegments.length,
    translatedCount: demoSegments.filter((segment) => segment.translated.trim()).length,
    invalidTranslationCount: 0,
    voicedCueCount: 0,
    hasVoiceTimeline: false,
    voiceTimelineStale: false,
    latestTranslationJobStatus: null,
    isActive: true,
  }],
  subtitles: demoSegments,
  jobs: [],
}

const demoProjects: ProjectSummaryInfo[] = [
  {
    projectId: demoProject.projectId,
    name: demoProject.name,
    status: 'COMPLETED',
    updatedAtUtc: new Date(Date.now() - 2 * 60 * 60 * 1000).toISOString(),
    needsRecovery: false,
    sourceFileName: demoVideo.fileName,
    durationSeconds: 522,
    videoWidth: 1920,
    videoHeight: 1080,
    workflowStage: 'exported',
  },
  {
    projectId: '3c600b0f-7852-415d-b771-409076b7b418',
    name: 'Phim ngắn cổ trang · Tập 03',
    status: 'READY',
    updatedAtUtc: new Date(Date.now() - 5 * 60 * 60 * 1000).toISOString(),
    needsRecovery: false,
    sourceFileName: 'co-trang-ep03.mp4',
    durationSeconds: 860,
    videoWidth: 1920,
    videoHeight: 1080,
    workflowStage: 'voiced',
  },
  {
    projectId: '6d692710-2a4c-43ea-8e56-68c0837959e2',
    name: 'Ẩm thực Tứ Xuyên đường phố',
    status: 'READY',
    updatedAtUtc: new Date(Date.now() - 26 * 60 * 60 * 1000).toISOString(),
    needsRecovery: false,
    sourceFileName: 'am-thuc-tu-xuyen.mp4',
    durationSeconds: 375,
    videoWidth: 1920,
    videoHeight: 1080,
    workflowStage: 'translated',
  },
  {
    projectId: 'a2bc8921-1c0e-47a2-9e54-7152e129b76c',
    name: 'Shorts du lịch Thượng Hải',
    status: 'READY',
    updatedAtUtc: new Date(Date.now() - 3 * 24 * 60 * 60 * 1000).toISOString(),
    needsRecovery: false,
    sourceFileName: 'thuong-hai-shorts.mp4',
    durationSeconds: 58,
    videoWidth: 1080,
    videoHeight: 1920,
    workflowStage: 'editing',
  },
  {
    projectId: 'af10d202-5df3-4142-bb02-9d1e86b01fb0',
    name: 'Khóa học tiếng Trung · Bài 05',
    status: 'PROCESSING',
    updatedAtUtc: new Date(Date.now() - 5 * 24 * 60 * 60 * 1000).toISOString(),
    needsRecovery: true,
    sourceFileName: 'tieng-trung-05.mkv',
    durationSeconds: 690,
    videoWidth: 1920,
    videoHeight: 1080,
    workflowStage: 'recovery',
  },
  {
    projectId: 'c42138e4-5c34-49d0-9438-0923f6e595e1',
    name: 'Phim tài liệu thiên nhiên',
    status: 'DRAFT',
    updatedAtUtc: new Date(Date.now() - 8 * 24 * 60 * 60 * 1000).toISOString(),
    needsRecovery: false,
    sourceFileName: null,
    durationSeconds: null,
    workflowStage: 'draft',
  },
]

const demoAuthState: AuthState = {
  status: 'authenticated',
  account: {
    userId: '70f167a8-49e9-4381-8dc7-215b957938bb',
    email: 'dungdev@tool-vietsub.vn',
    displayName: 'Dũng Developer',
    role: 'ADMIN',
    status: 'ACTIVE',
    emailConfirmed: true,
    createdAtUtc: '2026-08-01T02:00:00Z',
    lastLoginAtUtc: '2026-08-09T03:25:00Z',
  },
  entitlements: {
    plan: {
      code: 'PRO',
      displayName: 'Chuyên nghiệp',
      description: 'Đầy đủ công cụ dịch, tạo giọng và xử lý hàng loạt.',
      status: 'ACTIVE',
      startsAtUtc: '2026-08-01T00:00:00Z',
      endsAtUtc: null,
    },
    quota: {
      monthlyMinutes: 1200,
      usedMinutes: 286.5,
      reservedMinutes: 12.5,
      remainingMinutes: 901,
      maxVideoMinutes: 120,
      periodStartsAtUtc: '2026-08-01T00:00:00Z',
      periodEndsAtUtc: '2026-09-01T00:00:00Z',
    },
    features: [
      'subtitle.transcribe', 'subtitle.translate', 'voice.generate',
      'ocr.detect', 'video.export', 'batch.process',
    ],
    evaluatedAtUtc: '2026-08-09T03:25:00Z',
  },
  history: {
    page: 1,
    pageSize: 20,
    totalCount: 3,
    items: [
      { eventId: '1', operationCode: 'MEDIA_PROCESSING', quantity: 12.5, unitCode: 'MINUTE', occurredAtUtc: '2026-08-09T02:15:00Z', projectId: null, jobId: null },
      { eventId: '2', operationCode: 'TRANSCRIPTION', quantity: 12.5, unitCode: 'MINUTE', occurredAtUtc: '2026-08-08T09:30:00Z', projectId: null, jobId: null },
      { eventId: '3', operationCode: 'TTS', quantity: 1840, unitCode: 'CHARACTER', occurredAtUtc: '2026-08-08T09:41:00Z', projectId: null, jobId: null },
    ],
  },
}

const signedOutState: AuthState = {
  status: 'unauthenticated',
  account: null,
  entitlements: null,
  history: null,
}

const emptyRegistrationState: RegistrationState = {
  challenge: null,
  busy: false,
  operation: null,
  errorCode: null,
  errorMessage: null,
}

const emptyImportState: MediaImportState = {
  active: false,
  fileName: null,
  mode: 'COPY',
  percent: 0,
  bytesProcessed: 0,
  totalBytes: 0,
  megabytesPerSecond: 0,
}

const emptyFfmpegStatus: FfmpegRuntimeStatus = {
  state: 'MISSING',
  ready: false,
  managed: false,
  source: 'NONE',
  version: null,
  targetVersion: '9.0.1',
  ffmpegPath: null,
  ffprobePath: null,
  installDirectory: '',
  downloadBytes: 111253802,
  license: 'GPL-3.0',
  sourceUrl: 'https://github.com/FFmpeg/FFmpeg',
}

const otpPreviewChallenge: RegistrationChallenge = {
  challengeId: '03e775cb-089f-4c91-9d80-dc0578e433ee',
  maskedEmail: 'd***g@gmail.com',
  expiresAtUtc: new Date(Date.now() + 5 * 60_000).toISOString(),
  resendAtUtc: new Date(Date.now() + 60_000).toISOString(),
  resendsRemaining: 3,
}

function App() {
  const [authState, setAuthState] = useState<AuthState>(
    demoMode && !authPreviewMode ? demoAuthState : { ...signedOutState, status: 'loading' },
  )
  const [registrationState, setRegistrationState] = useState<RegistrationState>({
    ...emptyRegistrationState,
    challenge: authPreviewMode === 'otp' ? otpPreviewChallenge : null,
  })
  const [purchasePlans, setPurchasePlans] = useState<PlanCatalogItemInfo[]>([])
  const [purchasePlansLoading, setPurchasePlansLoading] = useState(false)
  const [purchaseBusy, setPurchaseBusy] = useState(false)
  const [purchasePollPending, setPurchasePollPending] = useState(false)
  const [purchaseCheckout, setPurchaseCheckout] = useState<PurchaseCheckoutInfo | null>(null)
  const [purchaseError, setPurchaseError] = useState<string | null>(null)
  const [video, setVideo] = useState<VideoInfo | null>(demoMode ? demoVideo : null)
  const [projects, setProjects] = useState<ProjectSummaryInfo[]>(demoMode ? demoProjects : [])
  const [currentProject, setCurrentProject] = useState<ProjectInfo | null>(
    demoMode
      ? (workspacePreviewMode === 'legacy-storage'
          ? {
              ...demoProject,
              aiStorage: {
                rootPath: 'C:\\Users\\Admin\\AppData\\Local\\TOOL_VIETSUB',
                freeBytes: 8.5 * 1024 * 1024 * 1024,
                usesLegacyLocation: true,
                recommendedPath: 'D:\\TOOL_VIETSUB_AI',
                pendingMigrationPath: null,
              },
              settings: {
                ...demoProject.settings,
                voice: {
                  ...demoProject.settings.voice,
                  voices: [
                    { voiceId: 'piper:vi-vn-vais1000', engine: 'piper', displayName: 'VAIS-1000', gender: 'Nữ', region: 'Việt Nam', style: 'Tự nhiên', modelVersion: 'medium', license: 'CC BY 4.0', installed: true, isCloud: false, requiresInstall: true, installState: 'READY' },
                    { voiceId: 'vieneu:minh-duc', engine: 'vieneu', displayName: 'Minh Đức', gender: 'Nam', region: 'Bắc', style: 'Tin tức', modelVersion: '3.2.5', license: 'Apache-2.0', installed: false, isCloud: false, requiresInstall: true, installState: 'MISSING' },
                    { voiceId: 'vieneu:pham-tuyen', engine: 'vieneu', displayName: 'Phạm Tuyên', gender: 'Nam', region: 'Bắc', style: 'Tự nhiên', modelVersion: '3.2.5', license: 'Apache-2.0', installed: false, isCloud: false, requiresInstall: true, installState: 'MISSING' },
                    { voiceId: 'vieneu:thai-son', engine: 'vieneu', displayName: 'Thái Sơn', gender: 'Nam', region: 'Nam', style: 'Kể chuyện', modelVersion: '3.2.5', license: 'Apache-2.0', installed: false, isCloud: false, requiresInstall: true, installState: 'REPAIR_REQUIRED' },
                    { voiceId: 'vieneu:truc-ly', engine: 'vieneu', displayName: 'Trúc Ly', gender: 'Nữ', region: 'Bắc', style: 'Tự nhiên', modelVersion: '3.2.5', license: 'Apache-2.0', installed: true, isCloud: false, requiresInstall: true, installState: 'READY' },
                    { voiceId: 'vieneu:ngoc-linh', engine: 'vieneu', displayName: 'Ngọc Linh', gender: 'Nữ', region: 'Bắc', style: 'Kể chuyện', modelVersion: '3.2.5', license: 'Apache-2.0', installed: false, isCloud: false, requiresInstall: true, installState: 'MISSING' },
                    { voiceId: 'fpt:banmai', engine: 'fpt', displayName: 'Ban Mai', gender: 'Nữ', region: 'Bắc', style: 'Tự nhiên', modelVersion: 'v5', license: 'FPT.AI Terms', installed: false, isCloud: true, requiresInstall: false, installState: 'ONLINE' },
                    { voiceId: 'fpt:lannhi', engine: 'fpt', displayName: 'Lan Nhi', gender: 'Nữ', region: 'Nam', style: 'Tự nhiên', modelVersion: 'v5', license: 'FPT.AI Terms', installed: false, isCloud: true, requiresInstall: false, installState: 'ONLINE' },
                    { voiceId: 'fpt:leminh', engine: 'fpt', displayName: 'Lê Minh', gender: 'Nam', region: 'Bắc', style: 'Tự nhiên', modelVersion: 'v5', license: 'FPT.AI Terms', installed: false, isCloud: true, requiresInstall: false, installState: 'ONLINE' },
                    { voiceId: 'fpt:myan', engine: 'fpt', displayName: 'Mỹ An', gender: 'Nữ', region: 'Trung', style: 'Tự nhiên', modelVersion: 'v5', license: 'FPT.AI Terms', installed: false, isCloud: true, requiresInstall: false, installState: 'ONLINE' },
                  ],
                },
              },
            }
          : demoProject)
      : null,
  )
  const [projectDialogOpen, setProjectDialogOpen] = useState(workspacePreviewMode === 'projects')
  const [importDialogOpen, setImportDialogOpen] = useState(workspacePreviewMode === 'import')
  const [projectBusy, setProjectBusy] = useState(false)
  const [jobBusy, setJobBusy] = useState(false)
  const [ocrRegionSelectorOpen, setOcrRegionSelectorOpen] = useState(false)
  const [ocrPreviewBusy, setOcrPreviewBusy] = useState(false)
  const [ocrPreviewResult, setOcrPreviewResult] = useState<OcrPreviewResult | null>(null)
  const [ocrPreviewError, setOcrPreviewError] = useState<string | null>(null)
  const [modelDownloadPercent, setModelDownloadPercent] = useState<number | null>(null)
  const [modelDownloadMessage, setModelDownloadMessage] = useState<string | null>(null)
  const [subtitleBusy, setSubtitleBusy] = useState(false)
  const [projectError, setProjectError] = useState<string | null>(null)
  const [importState, setImportState] = useState<MediaImportState>(emptyImportState)
  const [ffmpegStatus, setFfmpegStatus] = useState<FfmpegRuntimeStatus>(emptyFfmpegStatus)
  const [ffmpegProgress, setFfmpegProgress] = useState<FfmpegInstallProgress | null>(
    demoMode && workspacePreviewMode === 'ffmpeg'
      ? {
          phase: 'DOWNLOAD',
          percent: 32,
          message: 'Đang tải...',
          bytesProcessed: 35861299,
          totalBytes: 111253802,
        }
      : null,
  )
  const [ffmpegDialogOpen, setFfmpegDialogOpen] = useState(
    demoMode && (workspacePreviewMode === 'ffmpeg' || workspacePreviewMode === 'ffmpeg-ready'),
  )
  const [ffmpegError, setFfmpegError] = useState<string | null>(null)
  const [ffmpegPendingFileName, setFfmpegPendingFileName] = useState<string | null>(null)
  const [ffmpegForce, setFfmpegForce] = useState(false)
  const [segments, setSegments] = useState<SubtitleSegment[]>(demoMode ? demoSegments : [])
  const [selectedSegmentId, setSelectedSegmentId] = useState<number | null>(
    demoMode ? demoSegments[0].id : null,
  )
  const [activeNav, setActiveNav] = useState(() => {
    if (detachedPanelMode) return 'subtitle'
    if (['home', 'subtitle', 'library', 'account'].includes(initialView ?? '')) {
      return initialView!
    }
    return 'home'
  })
  const [homeQuery, setHomeQuery] = useState('')
  const [theme, setTheme] = useState<ThemeMode>(readSavedTheme)
  const [homeFilter, setHomeFilter] = useState<HomeFilter>('all')
  const [homeSort, setHomeSort] = useState<HomeSort>(readHomeSort)
  const [homeViewMode, setHomeViewMode] = useState<HomeViewMode>(readHomeViewMode)
  const homeFilterCounts = useMemo(() => countHomeFilterMatches(projects), [projects])
  const visibleHomeProjects = useMemo(
    () => filterAndSortHomeProjects(projects, { query: homeQuery, filter: homeFilter, sort: homeSort }),
    [projects, homeQuery, homeFilter, homeSort],
  )

  useEffect(() => {
    try {
      window.localStorage.setItem(homeSortStorageKey, homeSort)
    } catch {
      // Ignore storage write errors.
    }
  }, [homeSort])

  useEffect(() => {
    try {
      window.localStorage.setItem(homeViewModeStorageKey, homeViewMode)
    } catch {
      // Ignore storage write errors.
    }
  }, [homeViewMode])

  useEffect(() => {
    applyThemeToDocument(theme)
    persistTheme(theme)
    if (!detachedPanelMode) {
      notifyHostTheme(theme)
    }
  }, [theme])

  useEffect(() => subscribeThemeSync((nextTheme) => {
    setTheme((current) => current === nextTheme ? current : nextTheme)
  }), [])

  const themeTransitionTimerRef = useRef<number | null>(null)

  useEffect(() => () => {
    if (themeTransitionTimerRef.current !== null) {
      window.clearTimeout(themeTransitionTimerRef.current)
    }
  }, [])

  const toggleTheme = useCallback(() => {
    if (typeof document !== 'undefined') {
      document.documentElement.dataset.themeTransitioning = 'true'
      if (themeTransitionTimerRef.current !== null) {
        window.clearTimeout(themeTransitionTimerRef.current)
      }
      themeTransitionTimerRef.current = window.setTimeout(() => {
        delete document.documentElement.dataset.themeTransitioning
        themeTransitionTimerRef.current = null
      }, 360)
    }

    setTheme((current) => {
      const next: ThemeMode = current === 'dark' ? 'light' : 'dark'
      broadcastTheme(next)
      return next
    })
  }, [])
  const [playing, setPlaying] = useState(false)
  const [currentTime, setCurrentTime] = useState(0)
  const [playbackActive, setPlaybackActive] = useState(false)
  const [timelineFocusRequest, setTimelineFocusRequest] = useState<{
    sequence: number
    timeSeconds: number
  } | null>(null)
  const [playbackRate, setPlaybackRate] = useState(1)
  const [maximized, setMaximized] = useState(false)
  const [toasts, setToasts] = useState<ToastMessage[]>([])
  const [apiError, setApiError] = useState<ApiErrorState | null>(null)
  const [updateState, setUpdateState] = useState<AppUpdateState>(initialUpdateState)
  const [updateDialogOpen, setUpdateDialogOpen] = useState(false)
  const [translationRetryJob, setTranslationRetryJob] = useState<LocalJobInfo | null>(null)
  const [voiceSelectionOpen, setVoiceSelectionOpen] = useState(false)
  const [voicePreviewBusy, setVoicePreviewBusy] = useState(false)
  const [voicePreviewDataUrl, setVoicePreviewDataUrl] = useState<string | null>(null)
  const [backgroundMusicBusy, setBackgroundMusicBusy] = useState(false)
  const [aiStorageSelection, setAiStorageSelection] = useState<AiStorageSelection | null>(null)
  const [aiStorageProgress, setAiStorageProgress] = useState<{ percent: number, message: string } | null>(null)
  const [layoutSizes, setLayoutSizes] = useState<LayoutSizes>(readLayoutSizes)
  const [detachedPanelIds, setDetachedPanelIds] = useState<Set<DockablePanelId>>(() => new Set())
  const fileInputRef = useRef<HTMLInputElement>(null)
  const editorLayoutRef = useRef<HTMLElement>(null)
  const workspaceGridRef = useRef<HTMLDivElement>(null)
  const toastSequence = useRef(0)
  const timingWarningNotifications = useRef(new Set<string>())
  const subtitleStyleSaveTimer = useRef<number | null>(null)
  const audioSettingsSaveTimer = useRef<number | null>(null)
  const backgroundMusicSettingsSaveTimer = useRef<number | null>(null)
  const purchasePlansRequested = useRef(false)
  const purchaseSuccessOrder = useRef<string | null>(null)
  const purchaseAttempt = useRef<{ planCode: string, idempotencyKey: string } | null>(null)
  const currentProjectIdRef = useRef<string | null>(demoMode ? demoProject.projectId : null)
  const openEditorOnProjectStateRef = useRef(false)
  const projectOperationWatchdogRef = useRef<ProjectOperationWatchdog | null>(null)
  const ocrPreviewRequestRef = useRef<string | null>(null)
  const ocrPreviewSequenceRef = useRef(0)
  const panelSyncChannelRef = useRef<BroadcastChannel | null>(null)
  const panelSyncReadyRef = useRef(detachedPanelMode === null)
  const panelSyncApplyingRef = useRef(false)
  const panelSyncSnapshotRef = useRef<PanelSyncState>({
    playing,
    currentTime,
    playbackActive,
    playbackRate,
    selectedSegmentId,
    timelineFocusRequest,
  })
  panelSyncSnapshotRef.current = {
    playing,
    currentTime,
    playbackActive,
    playbackRate,
    selectedSegmentId,
    timelineFocusRequest,
  }

  const isAuthenticated = authState.status === 'authenticated'
    && Boolean(authState.account)
    && Boolean(authState.entitlements)

  useEffect(() => {
    if (!hasNativeHost() || detachedPanelMode) return
    if (isAuthenticated) {
      postToHost('window:layout', { mode: 'studio' })
    }
  }, [isAuthenticated])

  useEffect(() => {
    if (!detachedPanelMode) return

    const panelClass = `detached-panel-app--${detachedPanelMode}`
    document.body.classList.add('detached-panel-app', panelClass)
    return () => document.body.classList.remove('detached-panel-app', panelClass)
  }, [])

  useEffect(() => {
    if (!('BroadcastChannel' in window)) return

    const channel = new BroadcastChannel(panelSyncChannelName)
    panelSyncChannelRef.current = channel
    channel.addEventListener('message', (event: MessageEvent<PanelSyncMessage>) => {
      const message = event.data
      if (!message || typeof message !== 'object') return

      if (message.type === 'state:request' && !detachedPanelMode) {
        channel.postMessage({ type: 'state:update', state: panelSyncSnapshotRef.current } satisfies PanelSyncMessage)
        return
      }

      if (message.type === 'state:change' && !detachedPanelMode) {
        const state = message.state
        setPlaying(state.playing)
        setCurrentTime(state.currentTime)
        setPlaybackActive(state.playbackActive)
        setPlaybackRate(state.playbackRate)
        setSelectedSegmentId(state.selectedSegmentId)
        setTimelineFocusRequest(state.timelineFocusRequest)
        channel.postMessage({ type: 'state:update', state } satisfies PanelSyncMessage)
        return
      }

      if (message.type !== 'state:update' || !detachedPanelMode) return
      panelSyncReadyRef.current = true
      panelSyncApplyingRef.current = true
      const state = message.state
      setPlaying(state.playing)
      setCurrentTime(state.currentTime)
      setPlaybackActive(state.playbackActive)
      setPlaybackRate(state.playbackRate)
      setSelectedSegmentId(state.selectedSegmentId)
      setTimelineFocusRequest(state.timelineFocusRequest)
      window.setTimeout(() => {
        panelSyncApplyingRef.current = false
      }, 0)
    })

    if (detachedPanelMode) {
      channel.postMessage({ type: 'state:request' } satisfies PanelSyncMessage)
    }

    return () => {
      panelSyncChannelRef.current = null
      channel.close()
    }
  }, [])

  useEffect(() => {
    const channel = panelSyncChannelRef.current
    if (!channel || panelSyncApplyingRef.current
      || (detachedPanelMode && !panelSyncReadyRef.current)) return
    channel.postMessage({
      type: detachedPanelMode ? 'state:change' : 'state:update',
      state: panelSyncSnapshotRef.current,
    } satisfies PanelSyncMessage)
  }, [currentTime, playbackActive, playbackRate, playing, selectedSegmentId, timelineFocusRequest])

  useEffect(() => () => {
    if (subtitleStyleSaveTimer.current !== null) {
      window.clearTimeout(subtitleStyleSaveTimer.current)
    }
    if (audioSettingsSaveTimer.current !== null) {
      window.clearTimeout(audioSettingsSaveTimer.current)
    }
    if (backgroundMusicSettingsSaveTimer.current !== null) {
      window.clearTimeout(backgroundMusicSettingsSaveTimer.current)
    }
  }, [])

  useEffect(() => {
    if (subtitleStyleSaveTimer.current !== null) {
      window.clearTimeout(subtitleStyleSaveTimer.current)
      subtitleStyleSaveTimer.current = null
    }
    if (audioSettingsSaveTimer.current !== null) {
      window.clearTimeout(audioSettingsSaveTimer.current)
      audioSettingsSaveTimer.current = null
    }
    if (backgroundMusicSettingsSaveTimer.current !== null) {
      window.clearTimeout(backgroundMusicSettingsSaveTimer.current)
      backgroundMusicSettingsSaveTimer.current = null
    }
  }, [currentProject?.projectId])

  const fitLayout = useCallback((candidate: LayoutSizes, preferred?: ResizeTarget): LayoutSizes => {
    const workspaceWidth = workspaceGridRef.current?.clientWidth ?? Math.max(window.innerWidth - 20, 1160)
    const sidePanelBudget = Math.max(
      minSettingsWidth + minSubtitleWidth,
      workspaceWidth - (resizerSize * 2) - minPreviewWidth,
    )

    let settingsWidth = clamp(
      Math.round(candidate.settingsWidth),
      minSettingsWidth,
      Math.min(maxSettingsWidth, sidePanelBudget - minSubtitleWidth),
    )
    let subtitleWidth = clamp(
      Math.round(candidate.subtitleWidth),
      minSubtitleWidth,
      Math.min(maxSubtitleWidth, sidePanelBudget - minSettingsWidth),
    )

    if (settingsWidth + subtitleWidth > sidePanelBudget) {
      if (preferred === 'settings') {
        settingsWidth = Math.max(minSettingsWidth, sidePanelBudget - subtitleWidth)
      } else if (preferred === 'subtitles') {
        subtitleWidth = Math.max(minSubtitleWidth, sidePanelBudget - settingsWidth)
      } else {
        let overflow = settingsWidth + subtitleWidth - sidePanelBudget
        const settingsReduction = Math.min(
          Math.ceil(overflow / 2),
          settingsWidth - minSettingsWidth,
        )
        settingsWidth -= settingsReduction
        overflow -= settingsReduction
        subtitleWidth -= Math.min(overflow, subtitleWidth - minSubtitleWidth)
      }
    }

    const editorHeight = editorLayoutRef.current?.clientHeight ?? Math.max(window.innerHeight - 96, 0)
    const verticalLayout = fitVerticalEditorLayout({
      editorHeight,
      requestedTimelineHeight: candidate.timelineHeight,
      verticalPadding: editorVerticalPadding,
      resizerSize,
      preferredWorkspaceHeight: minWorkspaceHeight,
      preferredTimelineHeight: minTimelineHeight,
      minimumUsableWorkspaceHeight,
      minimumUsableTimelineHeight,
    })

    return {
      settingsWidth,
      subtitleWidth,
      timelineHeight: verticalLayout.timelineHeight,
    }
  }, [])

  useEffect(() => {
    const fitToViewport = () => {
      setLayoutSizes((current) => {
        const fitted = fitLayout(current)
        return fitted.settingsWidth === current.settingsWidth
          && fitted.subtitleWidth === current.subtitleWidth
          && fitted.timelineHeight === current.timelineHeight
          ? current
          : fitted
      })
    }

    fitToViewport()
    const observer = new ResizeObserver(fitToViewport)
    if (editorLayoutRef.current) observer.observe(editorLayoutRef.current)
    if (workspaceGridRef.current) observer.observe(workspaceGridRef.current)

    return () => observer.disconnect()
  }, [fitLayout])

  useEffect(() => {
    const saveTimer = window.setTimeout(() => {
      try {
        window.localStorage.setItem(layoutStorageKey, JSON.stringify(layoutSizes))
      } catch {
        // The layout remains usable even when local storage is unavailable.
      }
    }, 160)

    return () => window.clearTimeout(saveTimer)
  }, [layoutSizes])

  const beginResize = useCallback((target: ResizeTarget, event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return

    event.preventDefault()
    const startX = event.clientX
    const startY = event.clientY
    const startLayout = layoutSizes
    const resizingClass = target === 'timeline' ? 'is-resizing-rows' : 'is-resizing-columns'
    document.body.classList.add(resizingClass)

    const handlePointerMove = (pointerEvent: PointerEvent) => {
      const candidate = { ...startLayout }

      if (target === 'settings') {
        candidate.settingsWidth += pointerEvent.clientX - startX
      } else if (target === 'subtitles') {
        candidate.subtitleWidth -= pointerEvent.clientX - startX
      } else {
        candidate.timelineHeight -= pointerEvent.clientY - startY
      }

      setLayoutSizes(fitLayout(candidate, target))
    }

    const finishResize = () => {
      document.body.classList.remove(resizingClass)
      window.removeEventListener('pointermove', handlePointerMove)
      window.removeEventListener('pointerup', finishResize)
      window.removeEventListener('pointercancel', finishResize)
    }

    window.addEventListener('pointermove', handlePointerMove)
    window.addEventListener('pointerup', finishResize)
    window.addEventListener('pointercancel', finishResize)
  }, [fitLayout, layoutSizes])

  const resizeWithKeyboard = useCallback((
    target: ResizeTarget,
    event: ReactKeyboardEvent<HTMLDivElement>,
  ) => {
    const step = event.shiftKey ? 32 : 16
    let delta = 0

    if (target === 'settings') {
      if (event.key === 'ArrowLeft') delta = -step
      if (event.key === 'ArrowRight') delta = step
    } else if (target === 'subtitles') {
      if (event.key === 'ArrowLeft') delta = step
      if (event.key === 'ArrowRight') delta = -step
    } else {
      if (event.key === 'ArrowUp') delta = step
      if (event.key === 'ArrowDown') delta = -step
    }

    if (delta === 0) return
    event.preventDefault()

    setLayoutSizes((current) => {
      const candidate = { ...current }
      if (target === 'settings') candidate.settingsWidth += delta
      if (target === 'subtitles') candidate.subtitleWidth += delta
      if (target === 'timeline') candidate.timelineHeight += delta
      return fitLayout(candidate, target)
    })
  }, [fitLayout])

  const handlePanelDetachedChange = useCallback((panelId: DockablePanelId, detached: boolean) => {
    setDetachedPanelIds((current) => {
      if (current.has(panelId) === detached) return current
      const next = new Set(current)
      if (detached) next.add(panelId)
      else next.delete(panelId)
      return next
    })
  }, [])

  const settingsPanelDetached = detachedPanelIds.has('settings')
  const previewPanelDetached = detachedPanelIds.has('preview')
  const subtitlePanelDetached = detachedPanelIds.has('subtitles')
  const timelinePanelDetached = detachedPanelIds.has('timeline')
  const workspaceLayout = getWorkspaceGridLayout({
    settingsDetached: settingsPanelDetached,
    previewDetached: previewPanelDetached,
    subtitlesDetached: subtitlePanelDetached,
    settingsWidth: layoutSizes.settingsWidth,
    subtitlesWidth: layoutSizes.subtitleWidth,
    minimumSettingsWidth: minSettingsWidth,
    minimumPreviewWidth: minPreviewWidth,
    minimumSubtitlesWidth: minSubtitleWidth,
    resizerSize,
  })

  const editorLayoutStyle = {
    '--timeline-height': timelinePanelDetached ? '0px' : `${layoutSizes.timelineHeight}px`,
    '--timeline-resizer-size': timelinePanelDetached ? '0px' : `${resizerSize}px`,
  } as CSSProperties
  const workspaceGridStyle = {
    '--settings-panel-width': `${layoutSizes.settingsWidth}px`,
    '--subtitle-panel-width': `${layoutSizes.subtitleWidth}px`,
    gridTemplateColumns: workspaceLayout.gridTemplateColumns,
  } as CSSProperties

  const notify = useCallback((title: string, description: string, tone: ToastMessage['tone'] = 'info') => {
    toastSequence.current += 1
    const id = toastSequence.current
    setToasts((current) => [...current, { id, title, description, tone }])
    window.setTimeout(() => {
      setToasts((current) => current.filter((toast) => toast.id !== id))
    }, 4200)
  }, [])

  if (projectOperationWatchdogRef.current === null) {
    projectOperationWatchdogRef.current = new ProjectOperationWatchdog()
  }

  const clearProjectOperationWatchdog = useCallback(() => {
    projectOperationWatchdogRef.current?.clear()
  }, [])

  const startProjectOperation = useCallback((
    type: 'project:create' | 'project:open' | 'project:rename' | 'project:delete',
    payload: Record<string, unknown>,
  ) => {
    clearProjectOperationWatchdog()
    setProjectError(null)
    if (type === 'project:create' || type === 'project:open') {
      openEditorOnProjectStateRef.current = true
    }

    if (!hasNativeHost()) {
      setProjectBusy(false)
      if (type === 'project:open') {
        const targetId = String(payload.projectId ?? '')
        const matched = projects.find((item) => item.projectId === targetId)
        if (matched) {
          setCurrentProject((current) => ({
            ...(current ?? demoProject),
            projectId: matched.projectId,
            name: matched.name,
            status: matched.status,
            updatedAtUtc: matched.updatedAtUtc,
            needsRecovery: matched.needsRecovery,
          }))
          setActiveNav('subtitle')
          setProjectDialogOpen(false)
          return
        }
      }
      if (type === 'project:rename') {
        const targetId = String(payload.projectId ?? currentProject?.projectId ?? '')
        const nextName = String(payload.name ?? '').trim()
        if (targetId && nextName) {
          setProjects((current) => current.map((item) => (
            item.projectId === targetId ? { ...item, name: nextName } : item
          )))
          setCurrentProject((current) => current?.projectId === targetId
            ? { ...current, name: nextName }
            : current)
          setProjectDialogOpen(false)
          notify('Đã đổi tên dự án', `Dự án đã được đổi thành “${nextName}”.`, 'success')
          return
        }
      }
      if (type === 'project:delete') {
        const targetId = String(payload.projectId ?? '')
        if (targetId) {
          setProjects((current) => current.filter((item) => item.projectId !== targetId))
          if (currentProject?.projectId === targetId) {
            setCurrentProject(null)
            setVideo(null)
            setSegments([])
            setSelectedSegmentId(null)
          }
          notify('Đã xóa dự án', 'Dự án mẫu đã được xóa khỏi danh sách xem trước.', 'success')
          return
        }
      }
      setProjectError(PROJECT_HOST_UNAVAILABLE_MESSAGE)
      return
    }

    setProjectBusy(true)
    projectOperationWatchdogRef.current?.arm(() => {
      openEditorOnProjectStateRef.current = false
      setProjectBusy(false)
      setProjectError(PROJECT_OPERATION_TIMEOUT_MESSAGE)
      postToHost('project:recover')
    })
    postToHost(type, payload)
  }, [clearProjectOperationWatchdog, currentProject?.projectId, notify, projects])

  const loadPurchasePlans = useCallback(() => {
    if (!hasNativeHost()) return
    purchasePlansRequested.current = true
    setPurchasePlansLoading(true)
    postToHost('purchase:plans:load')
  }, [])

  const pollPurchaseStatus = useCallback(() => {
    if (!purchaseCheckout || purchasePollPending || purchaseCheckout.isPaid || purchaseCheckout.isExpired) return
    setPurchasePollPending(true)
    postToHost('purchase:checkout:status', { orderNumber: purchaseCheckout.orderNumber })
  }, [purchaseCheckout, purchasePollPending])

  const loadVideo = useCallback((nextVideo: VideoInfo) => {
    setVideo(nextVideo)
    setSegments(demoSegments)
    setSelectedSegmentId(demoSegments[0].id)
    setCurrentTime(0)
    setPlaying(false)
    setPlaybackActive(false)
    notify(
      'Đã nhập video',
      `${nextVideo.fileName} đã sẵn sàng trong trình biên tập UI.`,
      'success',
    )
  }, [notify])

  const handlePlaybackError = useCallback(() => {
    setPlaying(false)
    setPlaybackActive(false)
  }, [])

  const handleVoicePlaybackError = useCallback(() => {
    setPlaying(false)
    setPlaybackActive(false)
    notify(
      'Không thể phát giọng Việt',
      'Track giọng Việt chưa sẵn sàng hoặc file audio đã thay đổi. Hãy tạo giọng lại.',
      'warning',
    )
  }, [notify])

  const handleBackgroundMusicPlaybackError = useCallback(() => {
    notify(
      'Không thể phát nhạc nền',
      'File nhạc nền không còn sẵn sàng hoặc định dạng không thể phát thử.',
      'warning',
    )
  }, [notify])

  useEffect(() => {
    const unsubscribe = subscribeToHost((message) => {
      if (message.type === 'video:selected') {
        loadVideo({
          fileName: String(message.fileName ?? 'video.mp4'),
          extension: String(message.extension ?? 'MP4'),
          sizeBytes: Number(message.sizeBytes ?? 0),
          durationSeconds: timelineDuration,
        })
      }

      if (message.type === 'project:list' && Array.isArray(message.projects)) {
        setProjects(message.projects as ProjectSummaryInfo[])
      }

      if (message.type === 'home:thumbnail:ready') {
        const readyProjectId = String(message.projectId ?? '')
        const readySha256 = String(message.sourceSha256 ?? '').toLowerCase()
        const readyUrl = String(message.url ?? '')
        if (readyUrl) {
          setProjects((current) => current.map((project) => (
            project.projectId === readyProjectId
            || (readySha256 && project.sourceSha256?.toLowerCase() === readySha256)
              ? { ...project, thumbnailUrl: readyUrl }
              : project
          )))
        }
      }

      if (message.type === 'project:renamed') {
        clearProjectOperationWatchdog()
        setProjectBusy(false)
        setProjectError(null)
        setProjectDialogOpen(false)
        const renamedName = String(message.name ?? '')
        notify(
          'Đã đổi tên dự án',
          renamedName ? `Dự án đã được đổi thành “${renamedName}”.` : 'Tên dự án đã được cập nhật.',
          'success',
        )
      }

      if (message.type === 'project:deleted') {
        clearProjectOperationWatchdog()
        setProjectBusy(false)
        setProjectError(null)
        const deletedId = String(message.projectId ?? '')
        const wasCurrent = message.wasCurrent === true
        if (deletedId) {
          setProjects((current) => current.filter((item) => item.projectId !== deletedId))
        }
        if (wasCurrent || (deletedId && currentProjectIdRef.current === deletedId)) {
          currentProjectIdRef.current = null
          setCurrentProject(null)
          setVideo(null)
          setSegments([])
          setSelectedSegmentId(null)
          setPlaying(false)
          setPlaybackActive(false)
          setCurrentTime(0)
        }
        notify('Đã xóa dự án', 'Dự án và dữ liệu tạm trong workspace đã được xóa an toàn.', 'success')
      }

      if (message.type === 'project:busy') {
        setProjectBusy(true)
        setProjectError(null)
      }

      if (
        message.type === 'project:state'
        && typeof message.project === 'object'
        && message.project !== null
      ) {
        clearProjectOperationWatchdog()
        const project = message.project as ProjectInfo
        const projectChanged = currentProjectIdRef.current !== project.projectId
        currentProjectIdRef.current = project.projectId
        if (projectChanged) {
          setPlaying(false)
          setPlaybackActive(false)
          setCurrentTime(0)
          setVoicePreviewBusy(false)
          setVoicePreviewDataUrl(null)
          setOcrRegionSelectorOpen(false)
          setOcrPreviewBusy(false)
          setOcrPreviewResult(null)
          setOcrPreviewError(null)
          ocrPreviewRequestRef.current = null
        }
        setCurrentProject(project)
        setProjectBusy(false)
        setProjectError(null)
        setProjectDialogOpen(false)
        if (openEditorOnProjectStateRef.current) {
          openEditorOnProjectStateRef.current = false
          setActiveNav('subtitle')
        }
        setSegments(project.subtitles ?? [])
        setSelectedSegmentId((current) => (
          project.subtitles?.some((segment) => segment.id === current)
            ? current
            : project.subtitles?.[0]?.id ?? null
        ))
        if (project.video) {
          setVideo(project.video)
        } else {
          setVideo(null)
        }
      }

      if (message.type === 'ffmpeg:status'
        && typeof message.status === 'object'
        && message.status !== null) {
        const status = message.status as FfmpegRuntimeStatus
        setFfmpegStatus(status)
        if (status.ready) {
          setFfmpegDialogOpen(false)
          setFfmpegError(null)
          setFfmpegPendingFileName(null)
        }
      }

      if (message.type === 'ffmpeg:install:required'
        && typeof message.status === 'object'
        && message.status !== null) {
        setFfmpegStatus(message.status as FfmpegRuntimeStatus)
        setFfmpegPendingFileName(String(message.fileName ?? 'video'))
        setFfmpegProgress(null)
        setFfmpegError(null)
        setFfmpegForce(false)
        setFfmpegDialogOpen(true)
      }

      if (message.type === 'ffmpeg:install:progress'
        && typeof message.progress === 'object'
        && message.progress !== null) {
        const progress = message.progress as FfmpegInstallProgress
        if (progress.phase === 'READY') {
          setFfmpegProgress(null)
          return
        }
        setFfmpegProgress(progress)
        setFfmpegError(null)
        setFfmpegStatus((current) => ({ ...current, state: 'INSTALLING' }))
      }

      if (message.type === 'ffmpeg:install:completed'
        && typeof message.status === 'object'
        && message.status !== null) {
        const status = message.status as FfmpegRuntimeStatus
        setFfmpegStatus(status)
        setFfmpegProgress(null)
        setFfmpegError(null)
        setFfmpegDialogOpen(false)
        setFfmpegPendingFileName(null)
        notify('Công cụ video đã sẵn sàng', `FFmpeg ${status.version ?? status.targetVersion} đã được cài và xác minh.`, 'success')
      }

      if (message.type === 'ffmpeg:install:failed') {
        if (typeof message.status === 'object' && message.status !== null) {
          setFfmpegStatus({ ...(message.status as FfmpegRuntimeStatus), state: 'ERROR' })
        } else {
          setFfmpegStatus((current) => ({ ...current, state: 'ERROR' }))
        }
        setFfmpegProgress(null)
        setFfmpegError(String(message.message ?? 'Không thể cài FFmpeg.'))
        setFfmpegDialogOpen(true)
      }

      if (message.type === 'ffmpeg:install:cancelled') {
        if (typeof message.status === 'object' && message.status !== null) {
          setFfmpegStatus(message.status as FfmpegRuntimeStatus)
        }
        setFfmpegProgress(null)
        setFfmpegError(null)
        setFfmpegDialogOpen(false)
        setFfmpegPendingFileName(null)
      }

      if (message.type === 'video:import:started') {
        setImportDialogOpen(false)
        setImportState({
          ...emptyImportState,
          active: true,
          fileName: String(message.fileName ?? 'video'),
          mode: message.mode === 'LINK' ? 'LINK' : 'COPY',
        })
      }

      if (
        message.type === 'video:import:progress'
        && typeof message.progress === 'object'
        && message.progress !== null
      ) {
        const progress = message.progress as Record<string, unknown>
        setImportState((current) => ({
          ...current,
          active: true,
          percent: Number(progress.percent ?? 0),
          bytesProcessed: Number(progress.bytesProcessed ?? 0),
          totalBytes: Number(progress.totalBytes ?? 0),
          megabytesPerSecond: Number(progress.megabytesPerSecond ?? 0),
        }))
      }

      if (
        message.type === 'video:import:completed'
        && typeof message.video === 'object'
        && message.video !== null
      ) {
        const importedVideo = message.video as VideoInfo
        setImportState(emptyImportState)
        setVideo(importedVideo)
        setSegments([])
        setSelectedSegmentId(null)
        setCurrentTime(0)
        notify(
          'Video đã sẵn sàng',
          importedVideo.hasAudio === false
            ? 'Đã nhập video nhưng không phát hiện audio. Bạn vẫn có thể dùng OCR phụ đề cứng.'
            : `${importedVideo.fileName} đã được kiểm tra và bảo vệ trong workspace.`,
          importedVideo.hasAudio === false ? 'warning' : 'success',
        )
      }

      if (message.type === 'project:idle') {
        clearProjectOperationWatchdog()
        openEditorOnProjectStateRef.current = false
        setProjectBusy(false)
      }

      if (message.type === 'background-music:busy') {
        setBackgroundMusicBusy(Boolean(message.busy))
      }

      if (message.type === 'background-music:cancelled') {
        setBackgroundMusicBusy(false)
      }

      if (message.type === 'background-music:completed') {
        setBackgroundMusicBusy(false)
        notify(
          'Đã thêm nhạc nền',
          `${String(message.fileName ?? 'File nhạc')} đã được lưu trong project.`,
          'success',
        )
      }

      if (message.type === 'background-music:removed') {
        setBackgroundMusicBusy(false)
        notify('Đã xóa nhạc nền', 'Video sẽ không còn sử dụng track nhạc nền.', 'success')
      }

      if (message.type === 'job:changed' && typeof message.job === 'object' && message.job !== null) {
        const changedJob = message.job as ProjectInfo['jobs'][number]
        const changedProjectId = String(message.projectId ?? changedJob.projectId ?? '')
        if (changedProjectId
          && currentProjectIdRef.current
          && changedProjectId !== currentProjectIdRef.current) return
        setCurrentProject((current) => current ? ({
          ...current,
          jobs: current.jobs.some((job) => job.jobId === changedJob.jobId)
            ? current.jobs.map((job) => job.jobId === changedJob.jobId ? changedJob : job)
            : [...current.jobs, changedJob],
        }) : current)
        setJobBusy(changedJob.status === 'pending' || changedJob.status === 'running')
        const timingWarningCount = changedJob.voiceMetrics?.timingWarningCues ?? 0
        if (
          changedJob.status === 'completed'
          && changedJob.jobType.startsWith('SYNTHESIZE_VOICE_')
          && timingWarningCount > 0
          && !timingWarningNotifications.current.has(changedJob.jobId)
        ) {
          timingWarningNotifications.current.add(changedJob.jobId)
          setActiveNav('subtitle')
          notify(
            'Đã tạo giọng, có cảnh báo',
            `Đã tạo giọng thành công. ${timingWarningCount} cue dài hơn khung phụ đề; hãy mở Cảnh báo thời lượng để kiểm tra.`,
            'warning',
          )
        }
        if (changedJob.status === 'failed' && isCloudVoiceApiError(changedJob.errorCode ?? '')) {
          setApiError({
            code: changedJob.errorCode ?? 'FPT_PROVIDER_ERROR',
            message: changedJob.errorMessage ?? 'Không thể hoàn tất yêu cầu tạo giọng FPT.AI.',
            provider: 'FPT.AI',
          })
        }
        if (changedJob.status === 'failed' && ['VOICE_TIMING_REVIEW_REQUIRED', 'VOICE_DURATION_INVALID'].includes(changedJob.errorCode ?? '')) {
          setActiveNav('subtitle')
          notify(
            changedJob.errorCode === 'VOICE_DURATION_INVALID'
              ? 'Timeline có thời lượng không hợp lệ'
              : 'Cần kiểm duyệt thời lượng giọng',
            changedJob.errorMessage ?? 'Một số câu quá dài so với timeline. Hãy mở bộ lọc Cảnh báo thời lượng để kiểm tra.',
            'warning',
          )
        }
      }

      if (message.type === 'job:busy') {
        setJobBusy(true)
      }

      if (message.type === 'model:download:progress'
        && typeof message.progress === 'object'
        && message.progress !== null) {
        const progress = message.progress as { percent?: number, fileName?: string }
        const percent = Math.max(0, Math.min(100, Number(progress.percent ?? 0)))
        setModelDownloadPercent(percent)
        setModelDownloadMessage(`Đang tải ${String(progress.fileName ?? 'model giọng đọc')}.`)
        if (percent >= 100) {
          setModelDownloadPercent(null)
          setModelDownloadMessage(null)
        }
      }

      if (message.type === 'runtime:install:progress'
        && typeof message.progress === 'object'
        && message.progress !== null) {
        const progress = message.progress as { phase?: string, percent?: number, message?: string }
        const percent = Math.max(0, Math.min(100, Number(progress.percent ?? 0)))
        if (progress.phase === 'AI_STORAGE') {
          setAiStorageProgress({
            percent,
            message: String(progress.message ?? 'Đang xử lý dữ liệu AI local.'),
          })
        } else {
          setModelDownloadPercent(percent)
          setModelDownloadMessage(String(progress.message ?? 'Đang chuẩn bị bộ giọng local.'))
          if (percent >= 100) {
            setModelDownloadPercent(null)
            setModelDownloadMessage(null)
          }
        }
      }

      if (message.type === 'subtitle:busy') {
        setSubtitleBusy(true)
      }

      if (message.type === 'subtitle:saved') {
        setSubtitleBusy(false)
        const operation = String(message.operation ?? 'update')
        notify(
          operation === 'export' ? 'Đã xuất phụ đề' : 'Đã lưu phụ đề',
          operation === 'export'
            ? 'Tệp SRT tiếng Việt đã được ghi an toàn.'
            : 'Thay đổi đã được lưu vào workspace dự án.',
          'success',
        )
      }

      if (message.type === 'subtitle:cancelled') {
        setSubtitleBusy(false)
      }

      if (message.type === 'translation:settings:saved') {
        notify(
          'Đã lưu cấu hình dịch',
          'Bối cảnh, glossary và cấu hình Cloud đã được cập nhật.',
          'success',
        )
      }

      if (message.type === 'voice:settings:saved') {
        setProjectBusy(false)
        notify(
          'Đã lưu phân vai',
          'Cache audio chỉ được làm mới cho những câu bị đổi giọng.',
          'success',
        )
      }

      if (message.type === 'voice:cloud:settings:saved') {
        setProjectBusy(false)
        notify(
          'Đã lưu cấu hình FPT.AI',
          'API key được mã hóa theo tài khoản Windows và không nằm trong file project.',
          'success',
        )
      }

      if (message.type === 'voice:cloud:previewed') {
        setVoicePreviewBusy(false)
        setBackgroundMusicBusy(false)
        setVoicePreviewDataUrl(String(message.audioDataUrl ?? ''))
        notify('FPT.AI đã sẵn sàng', 'API key và giọng đọc đã được kiểm tra thành công.', 'success')
      }

      if (message.type === 'voice:model:installed') {
        setProjectBusy(false)
        setModelDownloadPercent(null)
        setModelDownloadMessage(null)
        notify('Đã cài bộ giọng', 'Model local đã sẵn sàng để tạo giọng.', 'success')
      }

      if (message.type === 'ai-storage:selected') {
        const destinationPath = String(message.destinationPath ?? '').trim()
        const currentPath = String(message.currentPath ?? '').trim()
        if (destinationPath && currentPath) {
          setAiStorageSelection({ destinationPath, currentPath })
          setAiStorageProgress(null)
        }
      }

      if (message.type === 'ai-storage:selection-cancelled') {
        setAiStorageSelection(null)
        setAiStorageProgress(null)
      }

      if (message.type === 'ai-storage:busy') {
        setProjectBusy(true)
        setAiStorageProgress({
          percent: 0,
          message: 'Đang kiểm tra thư mục và dung lượng trống.',
        })
      }

      if (message.type === 'ai-storage:saved') {
        setProjectBusy(false)
        setModelDownloadPercent(null)
        setAiStorageSelection(null)
        setAiStorageProgress(null)
        notify(
          'Đã đổi vị trí lưu AI',
          `Runtime, model và cache sẽ sử dụng ${String(message.destinationPath ?? 'thư mục mới')}.`,
          'success',
        )
      }

      if (message.type === 'ai-storage:discarded') {
        setProjectBusy(false)
        setAiStorageProgress(null)
        notify(
          'Đã bỏ bản migration tạm',
          'Vị trí AI hiện tại và dữ liệu nguồn vẫn được giữ nguyên.',
          'success',
        )
      }

      if (message.type === 'workspace:error') {
        clearProjectOperationWatchdog()
        const code = String(message.code ?? 'WORKSPACE_ERROR')
        const errorMessage = String(message.message ?? 'Không thể xử lý workspace.')
        setProjectBusy(false)
        setJobBusy(false)
        setModelDownloadPercent(null)
        setModelDownloadMessage(null)
        setSubtitleBusy(false)
        setImportState(emptyImportState)
        setVoicePreviewBusy(false)
        setProjectError(errorMessage)
        if (code.startsWith('AI_STORAGE_')) {
          setAiStorageProgress(null)
        }
        const isApiError = isCloudTranslationApiError(code) || isCloudVoiceApiError(code)
        if (isApiError) {
          setApiError({
            code,
            message: errorMessage,
            provider: isCloudVoiceApiError(code) ? 'FPT.AI' : inferTranslationProvider(errorMessage),
          })
        }
        if (code === 'PROJECT_REQUIRED' || code.startsWith('PROJECT_')) {
          setProjectDialogOpen(true)
        }
        if (!isApiError) {
        notify(
          code === 'MEDIA_IMPORT_CANCELLED' ? 'Đã hủy nhập video' : 'Chưa thể thực hiện',
          errorMessage,
          'warning',
        )
        }
      }

      if (message.type === 'window:state') {
        setMaximized(Boolean(message.maximized))
      }

      if (
        message.type === 'app:update:state'
        && typeof message.state === 'object'
        && message.state !== null
      ) {
        const nextUpdateState = message.state as AppUpdateState
        setUpdateState(nextUpdateState)
        if (nextUpdateState.updateAvailable || nextUpdateState.mandatory) {
          setUpdateDialogOpen(true)
        }
      }

      if (message.type === 'auth:state' && typeof message.state === 'object' && message.state !== null) {
        const nextState = message.state as AuthState
        setAuthState((current) => (
          nextState.status === 'loading' && current.status === 'authenticated'
            ? current
            : nextState
        ))
        if (nextState.status === 'authenticated') {
          setRegistrationState(emptyRegistrationState)
        } else if (nextState.status === 'unauthenticated') {
          clearProjectOperationWatchdog()
          currentProjectIdRef.current = null
          setProjects([])
          setCurrentProject(null)
          setVideo(null)
          setPurchaseCheckout(null)
          setPurchasePlans([])
          purchaseAttempt.current = null
          purchasePlansRequested.current = false
        }
      }

      if (message.type === 'ocr:preview:result'
        && String(message.requestId ?? '') === ocrPreviewRequestRef.current) {
        setOcrPreviewBusy(false)
        setOcrPreviewError(null)
        setOcrPreviewResult(message.result as OcrPreviewResult)
      }

      if (message.type === 'ocr:preview:failed'
        && String(message.requestId ?? '') === ocrPreviewRequestRef.current) {
        setOcrPreviewBusy(false)
        setOcrPreviewResult(null)
        setOcrPreviewError(String(message.message ?? 'Không thể quét thử vùng OCR.'))
      }

      if (message.type === 'purchase:plans' && Array.isArray(message.plans)) {
        setPurchasePlans(message.plans as PlanCatalogItemInfo[])
        setPurchasePlansLoading(false)
      }

      if (message.type === 'purchase:checkout:busy') {
        setPurchaseBusy(true)
        setPurchaseError(null)
      }

      if (message.type === 'purchase:checkout'
        && typeof message.checkout === 'object'
        && message.checkout !== null) {
        setPurchaseBusy(false)
        setPurchasePollPending(false)
        setPurchaseError(null)
        setPurchaseCheckout(message.checkout as PurchaseCheckoutInfo)
      }

      if (message.type === 'purchase:status'
        && typeof message.checkout === 'object'
        && message.checkout !== null) {
        setPurchasePollPending(false)
        setPurchaseError(null)
        setPurchaseCheckout(message.checkout as PurchaseCheckoutInfo)
      }

      if (message.type === 'purchase:error') {
        const operation = String(message.operation ?? 'checkout')
        const errorCode = String(message.code ?? 'PURCHASE_FAILED')
        const errorMessage = String(message.message ?? 'Không thể xử lý thanh toán.')
        if (operation === 'plans') {
          setPurchasePlansLoading(false)
          purchasePlansRequested.current = false
        } else if (operation === 'status') {
          setPurchasePollPending(false)
          setPurchaseError(errorMessage)
        } else {
          setPurchaseBusy(false)
          setPurchaseError(errorMessage)
          if (errorCode !== 'SERVER_UNAVAILABLE') purchaseAttempt.current = null
          notify('Chưa thể tạo thanh toán', errorMessage, 'warning')
        }
      }

      if (message.type === 'auth:register:busy') {
        const operation = message.operation === 'verify' || message.operation === 'resend'
          ? message.operation
          : 'start'
        setRegistrationState((current) => ({
          ...current,
          busy: true,
          operation,
          errorCode: null,
          errorMessage: null,
        }))
      }

      if (
        message.type === 'auth:register:challenge'
        && typeof message.challenge === 'object'
        && message.challenge !== null
      ) {
        setRegistrationState({
          ...emptyRegistrationState,
          challenge: message.challenge as RegistrationChallenge,
        })
      }

      if (message.type === 'auth:register:error') {
        setRegistrationState((current) => ({
          ...current,
          busy: false,
          operation: null,
          errorCode: String(message.code ?? 'REGISTRATION_FAILED'),
          errorMessage: String(message.message ?? 'Chưa thể xử lý đăng ký.'),
        }))
      }
    })

    postToHost('app:ready')
    if (!hasNativeHost()) {
      setAuthState(demoMode && !authPreviewMode ? demoAuthState : signedOutState)
    }
    return () => {
      clearProjectOperationWatchdog()
      unsubscribe()
    }
  }, [clearProjectOperationWatchdog, loadVideo, notify])

  useEffect(() => {
    if (authState.status === 'authenticated' && hasNativeHost()) {
      postToHost('project:list')
      postToHost('ffmpeg:status')
    }
  }, [authState.status])

  useEffect(() => {
    if (authState.status === 'authenticated'
      && activeNav === 'account'
      && !purchasePlansRequested.current) {
      loadPurchasePlans()
    }
  }, [activeNav, authState.status, loadPurchasePlans])

  useEffect(() => {
    if (!purchaseCheckout?.isPaid
      || purchaseSuccessOrder.current === purchaseCheckout.orderNumber) return
    purchaseSuccessOrder.current = purchaseCheckout.orderNumber
    purchaseAttempt.current = null
    setPurchasePollPending(false)
    notify('Thanh toán thành công', `Gói ${purchaseCheckout.planName} đã được kích hoạt.`, 'success')
    postToHost('auth:refresh')
    loadPurchasePlans()
  }, [loadPurchasePlans, notify, purchaseCheckout])

  useEffect(() => {
    if (!playing || !video || video.playbackUrl) return

    const timer = window.setInterval(() => {
      setCurrentTime((time) => {
        if (time >= video.durationSeconds) {
          setPlaying(false)
          setPlaybackActive(false)
          return video.durationSeconds
        }
        return Math.min(video.durationSeconds, time + 0.1 * playbackRate)
      })
    }, 100)

    return () => window.clearInterval(timer)
  }, [playbackRate, playing, video])

  const videoPlaybackIdentity = video
    ? `${currentProject?.projectId ?? 'browser'}:${video.sha256 ?? video.fileName}:${video.playbackUrl ?? ''}`
    : ''

  useEffect(() => {
    setPlaying(false)
    setPlaybackActive(false)
    setCurrentTime(0)
  }, [videoPlaybackIdentity])

  useEffect(() => {
    const source = video?.playbackUrl
    if (!source?.startsWith('blob:')) return
    return () => URL.revokeObjectURL(source)
  }, [video?.playbackUrl])

  const openVideo = () => {
    if (!currentProject && hasNativeHost()) {
      setProjectError(null)
      setProjectDialogOpen(true)
      notify('Chọn dự án', 'Hãy tạo hoặc mở dự án trước khi nhập video.', 'info')
      return
    }

    if (hasNativeHost()) {
      setImportDialogOpen(true)
      return
    }

    fileInputRef.current?.click()
  }

  const loadBrowserFile = (file: File) => {
    const extension = file.name.split('.').pop()?.toUpperCase() ?? 'VIDEO'
    loadVideo({
      fileName: file.name,
      extension,
      sizeBytes: file.size,
      durationSeconds: timelineDuration,
      playbackUrl: URL.createObjectURL(file),
    })
  }

  const togglePlayback = () => {
    if (!video) {
      notify('Chưa có video', 'Hãy nhập video trước khi sử dụng điều khiển phát.', 'warning')
      return
    }
    setPlaying((value) => {
      if (value) setPlaybackActive(false)
      return !value
    })
  }

  const handlePlaybackStateChange = useCallback((state: 'playing' | 'paused' | 'waiting') => {
    if (state === 'playing') {
      setPlaybackActive(true)
      setPlaying(true)
      return
    }

    setPlaybackActive(false)
    if (state === 'paused') setPlaying(false)
  }, [])

  useEffect(() => {
    const handleShortcut = (event: KeyboardEvent) => {
      if (activeNav !== 'subtitle' || projectDialogOpen || importDialogOpen || ocrRegionSelectorOpen) return
      const target = event.target as HTMLElement | null
      const isTyping = target?.matches('input, textarea, select, [contenteditable="true"]')

      if (event.ctrlKey && event.key.toLocaleLowerCase() === 'o') {
        event.preventDefault()
        openVideo()
      }

      if (!isTyping && event.code === 'Space') {
        event.preventDefault()
        togglePlayback()
      }

      if (!isTyping && event.key === 'Escape' && playing) {
        setPlaying(false)
      }
    }

    window.addEventListener('keydown', handleShortcut)
    return () => window.removeEventListener('keydown', handleShortcut)
  })

  const ocrRegion = normalizeOcrRegion(currentProject?.settings.ocrRegion)
  const activeRecognitionJob = currentProject?.jobs.find((job) => (
    ['pending', 'running', 'paused', 'interrupted'].includes(job.status)
  ))
  const displayedRecognitionJob = activeRecognitionJob ?? currentProject?.jobs.at(-1)
  const canStartOcrJob = !displayedRecognitionJob
    || ['completed', 'cancelled'].includes(displayedRecognitionJob.status)
  const projectRemovalRegions = currentProject?.settings.originalSubtitleRemovalRegions
  const subtitleRemoval: SubtitleRemovalSettings = {
    enabled: currentProject?.settings.removeOriginalSubtitles ?? false,
    mode: currentProject?.settings.originalSubtitleRemovalMode ?? 'blur',
    x: currentProject?.settings.originalSubtitleRegionX ?? 0.05,
    y: currentProject?.settings.originalSubtitleRegionY ?? 0.70,
    width: currentProject?.settings.originalSubtitleRegionWidth ?? 0.90,
    height: currentProject?.settings.originalSubtitleRegionHeight ?? 0.16,
    regions: projectRemovalRegions?.length
      ? projectRemovalRegions
      : currentProject?.settings.removeOriginalSubtitles ? [{
          id: 'legacy',
          x: currentProject?.settings.originalSubtitleRegionX ?? 0.05,
          y: currentProject?.settings.originalSubtitleRegionY ?? 0.70,
          width: currentProject?.settings.originalSubtitleRegionWidth ?? 0.90,
          height: currentProject?.settings.originalSubtitleRegionHeight ?? 0.16,
        }] : [],
  }

  const videoTransform: VideoTransformSettings = {
    flipHorizontal: currentProject?.settings.flipHorizontal ?? false,
    flipVertical: currentProject?.settings.flipVertical ?? false,
  }

  const updateVideoTransform = (next: VideoTransformSettings) => {
    setCurrentProject((current) => {
      if (!current) return current
      const settings = current.settings
      const horizontalChanged = (settings.flipHorizontal ?? false) !== next.flipHorizontal
      const verticalChanged = (settings.flipVertical ?? false) !== next.flipVertical
      if (!horizontalChanged && !verticalChanged) return current

      return {
        ...current,
        settings: {
          ...settings,
          flipHorizontal: next.flipHorizontal,
          flipVertical: next.flipVertical,
          originalSubtitleRegionX: horizontalChanged
            ? mirrorRegionCoordinate(settings.originalSubtitleRegionX, settings.originalSubtitleRegionWidth)
            : settings.originalSubtitleRegionX,
          originalSubtitleRegionY: verticalChanged
            ? mirrorRegionCoordinate(settings.originalSubtitleRegionY, settings.originalSubtitleRegionHeight)
            : settings.originalSubtitleRegionY,
          originalSubtitleRemovalRegions: settings.originalSubtitleRemovalRegions?.map((region) => ({
            ...region,
            x: horizontalChanged
              ? mirrorRegionCoordinate(region.x, region.width)
              : region.x,
            y: verticalChanged
              ? mirrorRegionCoordinate(region.y, region.height)
              : region.y,
          })),
        },
      }
    })
    if (hasNativeHost()) {
      postToHost('project:video-transform:update', next)
    }
  }

  const updateSubtitleRemoval = (next: SubtitleRemovalSettings) => {
    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        removeOriginalSubtitles: next.enabled,
        originalSubtitleRemovalMode: next.mode,
        originalSubtitleRegionX: next.x,
        originalSubtitleRegionY: next.y,
        originalSubtitleRegionWidth: next.width,
        originalSubtitleRegionHeight: next.height,
        originalSubtitleRemovalRegions: next.regions,
      },
    }) : current)
    if (hasNativeHost()) {
      postToHost('project:subtitle-removal:update', next)
    }
  }

  const subtitleStyle: SubtitleStyleSettings = currentProject?.settings.subtitleStyle
    ?? defaultSubtitleStyle

  const vietnameseSubtitlesEnabled = currentProject?.settings.vietnameseSubtitlesEnabled ?? true

  const updateVietnameseSubtitlesEnabled = (enabled: boolean) => {
    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        vietnameseSubtitlesEnabled: enabled,
      },
    }) : current)
    if (hasNativeHost()) {
      postToHost('project:vietnamese-subtitles:update', { enabled })
    }
  }

  const updateSubtitleStyle = (next: SubtitleStyleSettings) => {
    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        subtitleStyle: next,
      },
    }) : current)

    if (!hasNativeHost()) return
    if (subtitleStyleSaveTimer.current !== null) {
      window.clearTimeout(subtitleStyleSaveTimer.current)
    }
    subtitleStyleSaveTimer.current = window.setTimeout(() => {
      postToHost('project:subtitle-style:update', next)
      subtitleStyleSaveTimer.current = null
    }, 160)
  }

  const audioSettings: ProjectAudioSettings = {
    originalAudioEnabled: currentProject?.settings.originalAudioEnabled ?? true,
    originalAudioVolumePercent: currentProject?.settings.originalAudioVolumePercent ?? 85,
    vietnameseVoiceEnabled: currentProject?.settings.vietnameseVoiceEnabled ?? true,
    vietnameseVoiceVolumePercent: currentProject?.settings.vietnameseVoiceVolumePercent ?? 100,
  }
  const sourceAudioAvailable = Boolean(video && video.hasAudio !== false)
  const voicePreviewAvailable = Boolean(currentProject?.voicePlaybackUrl)
  const voiceTrackAvailable = voicePreviewAvailable && !currentProject?.voicePlaybackStale
  const backgroundMusicAvailable = Boolean(currentProject?.backgroundMusic)
  const backgroundMusicSettings: BackgroundMusicSettings = {
    enabled: currentProject?.settings.backgroundMusicEnabled ?? false,
    volumePercent: currentProject?.settings.backgroundMusicVolumePercent ?? 20,
    loopEnabled: currentProject?.settings.backgroundMusicLoopEnabled ?? true,
    startSeconds: currentProject?.settings.backgroundMusicStartSeconds ?? 0,
    trimStartSeconds: currentProject?.settings.backgroundMusicTrimStartSeconds ?? 0,
    fadeInSeconds: currentProject?.settings.backgroundMusicFadeInSeconds ?? 1,
    fadeOutSeconds: currentProject?.settings.backgroundMusicFadeOutSeconds ?? 2,
    duckingEnabled: currentProject?.settings.backgroundMusicDuckingEnabled ?? true,
  }

  const updateAudioSettings = (next: ProjectAudioSettings, immediate = false) => {
    const normalized: ProjectAudioSettings = {
      ...next,
      originalAudioVolumePercent: Math.min(100, Math.max(0, next.originalAudioVolumePercent)),
      vietnameseVoiceVolumePercent: Math.min(100, Math.max(0, next.vietnameseVoiceVolumePercent)),
    }
    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        ...normalized,
      },
    }) : current)

    if (!hasNativeHost()) return
    if (audioSettingsSaveTimer.current !== null) {
      window.clearTimeout(audioSettingsSaveTimer.current)
    }
    const save = () => {
      postToHost('project:audio-settings:update', normalized)
      audioSettingsSaveTimer.current = null
    }
    if (immediate) {
      save()
      return
    }
    audioSettingsSaveTimer.current = window.setTimeout(save, 160)
  }

  const updateBackgroundMusicSettings = (
    next: BackgroundMusicSettings,
    immediate = false,
  ) => {
    const musicDuration = currentProject?.backgroundMusic?.durationSeconds ?? Number.MAX_SAFE_INTEGER
    const videoDuration = video?.durationSeconds ?? 24 * 60 * 60
    const normalized: BackgroundMusicSettings = {
      enabled: next.enabled && backgroundMusicAvailable,
      volumePercent: Math.min(100, Math.max(0, next.volumePercent)),
      loopEnabled: next.loopEnabled,
      startSeconds: Math.min(videoDuration, Math.max(0, next.startSeconds)),
      trimStartSeconds: Math.min(Math.max(0, musicDuration - 0.01), Math.max(0, next.trimStartSeconds)),
      fadeInSeconds: Math.min(30, Math.max(0, next.fadeInSeconds)),
      fadeOutSeconds: Math.min(30, Math.max(0, next.fadeOutSeconds)),
      duckingEnabled: next.duckingEnabled,
    }
    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        backgroundMusicEnabled: normalized.enabled,
        backgroundMusicVolumePercent: normalized.volumePercent,
        backgroundMusicLoopEnabled: normalized.loopEnabled,
        backgroundMusicStartSeconds: normalized.startSeconds,
        backgroundMusicTrimStartSeconds: normalized.trimStartSeconds,
        backgroundMusicFadeInSeconds: normalized.fadeInSeconds,
        backgroundMusicFadeOutSeconds: normalized.fadeOutSeconds,
        backgroundMusicDuckingEnabled: normalized.duckingEnabled,
      },
    }) : current)

    if (!hasNativeHost()) return
    if (backgroundMusicSettingsSaveTimer.current !== null) {
      window.clearTimeout(backgroundMusicSettingsSaveTimer.current)
    }
    const save = () => {
      postToHost('project:background-music:settings:update', normalized)
      backgroundMusicSettingsSaveTimer.current = null
    }
    if (immediate) {
      save()
      return
    }
    backgroundMusicSettingsSaveTimer.current = window.setTimeout(save, 160)
  }

  const updateSubtitleSegment = (cueId: string, original: string, translated: string) => {
    if (hasNativeHost()) {
      setSubtitleBusy(true)
      postToHost('subtitle:update', { cueId, original, translated })
      return
    }

    const updateLocalSegment = (segment: SubtitleSegment): SubtitleSegment => {
      if (segment.cueId !== cueId) return segment
      const voiceStillMatches = segment.translated.trim() === translated.trim()
        && Boolean(segment.hasVoice)
      return {
        ...segment,
        original,
        translated,
        hasVoice: voiceStillMatches,
        status: !translated.trim()
          ? 'review'
          : voiceStillMatches ? 'translated' : 'missing-audio',
      }
    }

    setSegments((current) => current.map(updateLocalSegment))
    setCurrentProject((current) => current ? ({
      ...current,
      voicePlaybackStale: current.voicePlaybackStale
        || Boolean(current.voicePlaybackUrl && current.subtitles.some((segment) => (
          segment.cueId === cueId && segment.translated.trim() !== translated.trim()
        ))),
      subtitles: current.subtitles.map(updateLocalSegment),
    }) : current)
    notify(
      'Đã cập nhật bản dịch',
      'Chế độ xem trước đã cập nhật. Audio cần được tạo lại nếu nội dung đã thay đổi.',
      'success',
    )
  }

  const updateVoiceSettings = (
    defaultVoiceId: string,
    speakerVoiceIds: Record<string, string>,
    speed = currentProject?.settings.voice.speed ?? 0,
  ) => {
    setProjectBusy(true)
    if (hasNativeHost()) {
      postToHost('project:voice-settings:update', { defaultVoiceId, speakerVoiceIds, speed })
      return
    }

    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        voice: { ...current.settings.voice, defaultVoiceId, speakerVoiceIds, speed },
      },
    }) : current)
    setProjectBusy(false)
  }

  const installVoice = (voiceId: string) => {
    setProjectBusy(true)
    setModelDownloadPercent(0)
    setModelDownloadMessage('Đang kiểm tra bộ giọng đã có trên máy.')
    if (hasNativeHost()) {
      postToHost('voice:model:install', { voiceId })
      return
    }

    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        voice: {
          ...current.settings.voice,
          voices: current.settings.voice.voices.map((voice) => (
            !voice.isCloud && voice.engine === (voiceId.startsWith('vieneu:') ? 'vieneu' : 'piper')
              ? { ...voice, installed: true, installState: 'READY' }
              : voice
          )),
        },
      },
    }) : current)
    setProjectBusy(false)
    setModelDownloadPercent(null)
    setModelDownloadMessage(null)
  }

  const openVoiceSelection = () => {
    if (!currentProject?.settings.voice.voices.length) {
      notify('Chưa có giọng đọc', 'Không tìm thấy giọng local hoặc online để tạo audio.', 'warning')
      return
    }
    setVoicePreviewDataUrl(null)
    setVoiceSelectionOpen(true)
  }

  const startVoiceSynthesis = (
    voiceId: string,
    speed: number,
    apiKey?: string,
    forcePhraseRegeneration = false,
  ) => {
    setVoiceSelectionOpen(false)
    setVoicePreviewDataUrl(null)
    setJobBusy(true)
    if (hasNativeHost()) {
      postToHost('job:voice:synthesize', { voiceId, speed, apiKey, forcePhraseRegeneration })
      return
    }

    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        voice: {
          ...current.settings.voice,
          defaultVoiceId: voiceId,
          speed,
          fptApiKeyConfigured: current.settings.voice.fptApiKeyConfigured || Boolean(apiKey),
        },
      },
    }) : current)
    setJobBusy(false)
    notify('Đã chọn giọng đọc', 'Bản xem trước đã ghi nhận giọng mặc định mới.', 'success')
  }

  const previewFptVoice = (voiceId: string, speed: number, apiKey?: string) => {
    setVoicePreviewBusy(true)
    setVoicePreviewDataUrl(null)
    if (hasNativeHost()) {
      postToHost('voice:cloud:preview', { voiceId, speed, apiKey })
      return
    }

    window.setTimeout(() => {
      setVoicePreviewBusy(false)
      notify('Cần chạy trong ứng dụng desktop', 'Bản preview web không thể gọi FPT.AI vì API key chỉ lưu ở Windows host.', 'warning')
    }, 300)
  }

  const updateFptVoiceCredential = (apiKey?: string, clearApiKey = false) => {
    setProjectBusy(true)
    if (hasNativeHost()) {
      postToHost('project:voice-cloud-settings:update', { apiKey, clearApiKey })
      return
    }

    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        voice: {
          ...current.settings.voice,
          fptApiKeyConfigured: clearApiKey ? false : Boolean(apiKey) || current.settings.voice.fptApiKeyConfigured,
        },
      },
    }) : current)
    setProjectBusy(false)
  }

  const updateSubtitleVoice = (cueId: string, speaker: string, voiceId: string | null) => {
    if (hasNativeHost()) {
      setSubtitleBusy(true)
      postToHost('subtitle:voice:update', { cueId, speaker, voiceId })
      return
    }

    const settings = currentProject?.settings.voice ?? defaultVoiceSettings
    const resolvedVoiceId = voiceId
      || settings.speakerVoiceIds[speaker]
      || settings.defaultVoiceId
    const update = (segment: SubtitleSegment): SubtitleSegment => segment.cueId === cueId
      ? { ...segment, speaker, voiceId, resolvedVoiceId, hasVoice: false, status: 'missing-audio' }
      : segment
    setSegments((current) => current.map(update))
    setCurrentProject((current) => current ? ({
      ...current,
      voicePlaybackStale: current.voicePlaybackStale || Boolean(current.voicePlaybackUrl),
      subtitles: current.subtitles.map(update),
    }) : current)
  }

  const showFloatingUpdateLauncher = isAuthenticated
    && (activeNav === 'account' || updateState.updateAvailable)

  const updateUi = (
    <>
      {showFloatingUpdateLauncher ? (
        <button
          type="button"
          className={`app-update-launcher app-update-launcher--${updateState.status}`}
          onClick={() => setUpdateDialogOpen(true)}
          title="Mở trung tâm cập nhật"
        >
          {updateState.updateAvailable ? <Download size={14} /> : <ShieldCheck size={14} />}
          <span>v{updateState.currentVersion}</span>
          {updateState.updateAvailable ? <strong>Có bản mới</strong> : null}
        </button>
      ) : null}

      <AppUpdateDialog
        open={updateDialogOpen}
        state={updateState}
        onClose={() => setUpdateDialogOpen(false)}
        onCheck={() => postToHost('app:update:check')}
        onDownload={() => postToHost('app:update:download')}
        onCancel={() => postToHost('app:update:cancel')}
        onInstall={() => postToHost('app:update:install')}
      />
    </>
  )

  if (detachedPanelMode
    && (authState.status !== 'authenticated' || !authState.account || !authState.entitlements)) {
    return <div className="detached-panel-loading">Đang đồng bộ bảng điều khiển…</div>
  }

  const updateOcrRegion = (next: OcrRegion, persist = true) => {
    const normalized = normalizeOcrRegion(next)
    setCurrentProject((current) => current ? ({
      ...current,
      settings: {
        ...current.settings,
        ocrRegion: normalized,
      },
    }) : current)
    if (persist && hasNativeHost()) {
      postToHost('project:ocr-region:update', normalized)
    }
  }

  const requestOcrPreview = (timeSeconds: number, region: OcrRegion) => {
    setOcrPreviewResult(null)
    setOcrPreviewError(null)
    if (!hasNativeHost()) {
      setOcrPreviewBusy(false)
      setOcrPreviewResult({ lines: [], averageConfidence: 0 })
      return
    }

    ocrPreviewSequenceRef.current += 1
    const requestId = `ocr-preview-${Date.now()}-${ocrPreviewSequenceRef.current}`
    ocrPreviewRequestRef.current = requestId
    setOcrPreviewBusy(true)
    postToHost('ocr:preview', { requestId, timeSeconds, ...normalizeOcrRegion(region) })
  }

  const openOcrRegionSelector = () => {
    setPlaying(false)
    setPlaybackActive(false)
    setOcrPreviewBusy(false)
    setOcrPreviewResult(null)
    setOcrPreviewError(null)
    ocrPreviewRequestRef.current = null
    setOcrRegionSelectorOpen(true)
  }

  if (authState.status !== 'authenticated' || !authState.account || !authState.entitlements) {
    return (
      <>
        <AuthScreen
          authState={authState}
          registrationState={registrationState}
          initialMode={authPreviewMode === 'register' || authPreviewMode === 'otp' ? 'register' : 'login'}
          maximized={maximized}
          theme={theme}
          onToggleTheme={toggleTheme}
          onLogin={(email, password) => {
          if (hasNativeHost()) {
            postToHost('auth:login', { email, password })
            return
          }
          setAuthState({
            ...signedOutState,
            errorMessage: 'Màn hình xem trước chưa kết nối với WinForms host.',
          })
        }}
        onRegister={(displayName, email, password) => {
          setRegistrationState((current) => ({
            ...current,
            busy: true,
            operation: 'start',
            errorCode: null,
            errorMessage: null,
          }))
          if (hasNativeHost()) {
            postToHost('auth:register:start', { displayName, email, password })
            return
          }
          window.setTimeout(() => {
            setRegistrationState({ ...emptyRegistrationState, challenge: otpPreviewChallenge })
          }, 500)
        }}
        onVerifyOtp={(challengeId, otp) => {
          setRegistrationState((current) => ({
            ...current,
            busy: true,
            operation: 'verify',
            errorCode: null,
            errorMessage: null,
          }))
          if (hasNativeHost()) postToHost('auth:register:verify', { challengeId, otp })
        }}
        onResendOtp={(challengeId) => {
          setRegistrationState((current) => ({
            ...current,
            busy: true,
            operation: 'resend',
            errorCode: null,
            errorMessage: null,
          }))
          if (hasNativeHost()) postToHost('auth:register:resend', { challengeId })
        }}
          onResetRegistration={() => setRegistrationState(emptyRegistrationState)}
          onRetry={() => postToHost('auth:refresh')}
          onClearError={() => {
            setAuthState((current) => (
              current.errorMessage || current.errorCode
                ? { ...current, errorCode: null, errorMessage: null }
                : current
            ))
            setRegistrationState((current) => (
              current.errorMessage || current.errorCode
                ? { ...current, errorCode: null, errorMessage: null }
                : current
            ))
          }}
        />
        {updateUi}
      </>
    )
  }

  const handleNavChange = (nextNav: string) => {
    if (nextNav === 'home') {
      setPlaying(false)
      setPlaybackActive(false)
      if (hasNativeHost()) {
        if (detachedPanelIds.size > 0) postToHost('panel:dock-all')
        postToHost('project:list')
      }
    }
    setActiveNav(nextNav)
  }

  const openNewProjectDialog = () => {
    setProjectError(null)
    setProjectDialogOpen(true)
    if (hasNativeHost()) postToHost('project:list')
  }

  const createProjectWithVideo = (name?: string) => {
    if (!hasNativeHost()) {
      setProjectDialogOpen(false)
      setActiveNav('subtitle')
      fileInputRef.current?.click()
      return
    }
    setProjectError(null)
    setProjectDialogOpen(false)
    openEditorOnProjectStateRef.current = true
    postToHost('project:create-with-video', { name: name ?? '', mode: 'copy' })
  }

  return (
    <div className="app-shell">
      <a className="skip-link" href="#editor-workspace">Đi tới vùng biên tập</a>

      <Header
        video={video}
        maximized={maximized}
        activeNav={activeNav}
        theme={theme}
        onToggleTheme={toggleTheme}
        account={authState.account}
        currentProject={currentProject}
        homeControls={{
          query: homeQuery,
          filter: homeFilter,
          sort: homeSort,
          viewMode: homeViewMode,
          filterCounts: homeFilterCounts,
          visibleCount: visibleHomeProjects.length,
          onQueryChange: setHomeQuery,
          onFilterChange: setHomeFilter,
          onSortChange: setHomeSort,
          onViewModeChange: setHomeViewMode,
          onReset: () => {
            setHomeQuery('')
            setHomeFilter('all')
            setHomeSort('newest')
          },
        }}
        onNavChange={handleNavChange}
        onOpenProjects={openNewProjectDialog}
        onCreateProject={openNewProjectDialog}
        onOpenVideo={openVideo}
        onExportVideo={() => {
          if (audioSettings.vietnameseVoiceEnabled && currentProject?.voicePlaybackStale) {
            notify(
              'Giọng Việt cần tạo lại',
              'Bạn vẫn có thể nghe bản cũ để kiểm tra, nhưng cần tạo giọng lại trước khi xuất video.',
              'warning',
            )
            return
          }
          if ((!sourceAudioAvailable || !audioSettings.originalAudioEnabled)
            && (!voiceTrackAvailable || !audioSettings.vietnameseVoiceEnabled)
            && (!backgroundMusicAvailable || !backgroundMusicSettings.enabled)) {
            notify(
              'Chưa có track âm thanh đang bật',
              voiceTrackAvailable
                ? 'Hãy bật Âm gốc, Giọng Việt hoặc Nhạc nền trước khi xuất video.'
                : 'Hãy tạo giọng Việt, chọn Nhạc nền hoặc bật lại Âm gốc trước khi xuất video.',
              'warning',
            )
            return
          }
          postToHost('video:export')
        }}
        onNotify={notify}
      />

      <div key={activeNav} className="studio-page-transition">
      {activeNav === 'home' ? (
        <HomeWorkspace
          totalProjectCount={projects.length}
          projects={visibleHomeProjects}
          viewMode={homeViewMode}
          currentProjectId={currentProject?.projectId ?? null}
          busy={projectBusy}
          onOpenProject={(projectId) => startProjectOperation('project:open', { projectId })}
          onCreateProject={openNewProjectDialog}
          onCreateProjectWithVideo={() => createProjectWithVideo()}
          onRenameProject={(projectId, name) => startProjectOperation('project:rename', { projectId, name })}
          onDeleteProject={(projectId) => startProjectOperation('project:delete', { projectId })}
          onOpenProjectFolder={(projectId, target) => {
            if (!hasNativeHost()) {
              notify('Chỉ dùng trong ứng dụng', 'Mở thư mục hoạt động trên bản Windows desktop.', 'info')
              return
            }
            postToHost('project:folder:open', { projectId, target })
          }}
          onResetFilters={() => {
            setHomeQuery('')
            setHomeFilter('all')
            setHomeSort('newest')
          }}
          onDropVideo={(file) => {
            if (hasNativeHost()) {
              const baseName = file.name.replace(/\.[^.]+$/, '').trim()
              createProjectWithVideo(baseName || undefined)
              return
            }
            loadBrowserFile(file)
            setActiveNav('subtitle')
          }}
        />
      ) : activeNav === 'account' ? (
        <AccountView
          account={authState.account}
          entitlements={authState.entitlements}
          history={authState.history}
          ffmpegStatus={ffmpegStatus}
          ffmpegProgress={ffmpegProgress}
          plans={purchasePlans}
          plansLoading={purchasePlansLoading}
          purchaseBusy={purchaseBusy}
          onRefresh={() => {
            postToHost('auth:refresh')
            loadPurchasePlans()
          }}
          onLogout={() => postToHost('auth:logout')}
          onManageFfmpeg={() => {
            if (jobBusy || importState.active) {
              notify('Công cụ video đang được sử dụng', 'Hãy chờ tác vụ video hiện tại hoàn tất trước khi cài lại FFmpeg.', 'warning')
              return
            }
            setFfmpegForce(ffmpegStatus.ready)
            setFfmpegPendingFileName(null)
            setFfmpegError(null)
            setFfmpegDialogOpen(true)
          }}
          onSelectFfmpegFolder={() => {
            if (jobBusy || importState.active) {
              notify('Công cụ video đang được sử dụng', 'Hãy chờ tác vụ video hiện tại hoàn tất trước khi đổi thư mục FFmpeg.', 'warning')
              return
            }
            postToHost('ffmpeg:folder:select')
          }}
          onOpenFfmpegFolder={() => postToHost('ffmpeg:folder:open')}
          onPurchasePlan={(selectedPlan) => {
            const currentAttempt = purchaseAttempt.current
            const idempotencyKey = currentAttempt?.planCode === selectedPlan.code
              ? currentAttempt.idempotencyKey
              : typeof crypto.randomUUID === 'function'
                ? crypto.randomUUID()
                : `purchase-${Date.now()}-${Math.random().toString(16).slice(2)}`
            purchaseAttempt.current = { planCode: selectedPlan.code, idempotencyKey }
            setPurchaseBusy(true)
            setPurchaseError(null)
            purchaseSuccessOrder.current = null
            postToHost('purchase:checkout:create', {
              planCode: selectedPlan.code,
              expectedPriceAmount: selectedPlan.priceAmount,
              idempotencyKey,
            })
          }}
        />
      ) : activeNav === 'library' ? (
        <VoiceWorkspace
          mode="library"
          settings={currentProject?.settings.voice ?? null}
          segments={segments}
          busy={projectBusy || subtitleBusy || jobBusy}
          downloadPercent={modelDownloadPercent}
          downloadMessage={modelDownloadMessage}
          storage={currentProject?.aiStorage ?? null}
          onSave={updateVoiceSettings}
          onSaveFptCredential={updateFptVoiceCredential}
          onInstall={installVoice}
          onSynthesize={openVoiceSelection}
          onSelectStorage={() => postToHost('ai-storage:select')}
          onResumeStorage={(destinationPath) => {
            const currentPath = currentProject?.aiStorage.rootPath
            if (!currentPath || projectBusy) return
            setAiStorageSelection({ currentPath, destinationPath })
            setProjectBusy(true)
            setAiStorageProgress({
              percent: 0,
              message: 'Đang tiếp tục migration còn dang dở.',
            })
            postToHost('ai-storage:change', { destinationPath, migrateExisting: true })
          }}
          onDiscardPendingStorage={() => {
            if (projectBusy) return
            setProjectBusy(true)
            postToHost('ai-storage:discard-pending')
          }}
        />
      ) : (
        <EditorErrorBoundary
          resetKey={currentProject?.projectId ?? 'empty-project'}
          onOpenProjects={() => {
            setProjectBusy(false)
            setProjectDialogOpen(true)
          }}
        >
        <main
          ref={editorLayoutRef}
          id="editor-workspace"
          className="editor-layout"
          style={editorLayoutStyle}
        >
        <div ref={workspaceGridRef} className="workspace-grid" style={workspaceGridStyle}>
          <DockablePanel panelId="settings" title="Thiết lập" defaultWidth={520} defaultHeight={720} onDetachedChange={handlePanelDetachedChange}>
          <SettingsPanel
            key={currentProject?.projectId ?? 'empty-project'}
            projectKey={currentProject?.projectId ?? 'empty-project'}
            sourceLanguageCode={currentProject?.sourceLanguageCode ?? 'auto'}
            ocrLanguageCode={currentProject?.settings?.ocrLanguageCode ?? 'auto'}
            ocrRegion={ocrRegion}
            ocrProcessingProfile={currentProject?.settings?.ocrProcessingProfile ?? 'BALANCED'}
            translationSettings={currentProject?.settings?.translation ?? defaultTranslationSettings}
            subtitleCount={segments.length}
            subtitleSpeakers={Array.from(new Set(
              segments
                .map((segment) => segment.speaker?.trim())
                .filter((value): value is string => Boolean(value)),
            )).sort((left, right) => left.localeCompare(right, 'vi'))}
            subtitleRemoval={subtitleRemoval}
            subtitleStyle={subtitleStyle}
            voiceSettings={currentProject?.settings?.voice ?? null}
            voicePreviewBusy={voicePreviewBusy}
            canPrepareAudio={Boolean(video?.hasAudio ?? video)}
            canRunOcr={Boolean(video)}
            audioJob={currentProject?.jobs
              .filter((job) => job.jobType === 'EXTRACT_AUDIO')
              .at(-1) ?? null}
            transcriptionJob={currentProject?.jobs
              .filter((job) => job.jobType === 'TRANSCRIBE_LOCAL')
              .at(-1) ?? null}
            ocrJob={currentProject?.jobs
              .filter((job) => job.jobType === 'OCR_LOCAL')
              .at(-1) ?? null}
            pipelineJob={currentProject?.jobs.at(-1) ?? null}
            modelDownloadPercent={modelDownloadPercent}
            jobBusy={jobBusy}
            onLanguageSettingsChange={(sourceLanguageCode, ocrLanguageCode, ocrProcessingProfile) => {
              postToHost('project:settings:update', {
                sourceLanguageCode,
                ocrLanguageCode,
                ocrProcessingProfile,
              })
            }}
            onTranslationSettingsChange={(settings) => {
              if (hasNativeHost()) {
                postToHost('project:translation-settings:update', {
                  ...settings,
                })
                return
              }
              setCurrentProject((current) => current ? ({
                ...current,
                settings: {
                  ...current.settings,
                  translationModelId: settings.modelId,
                  translation: settings,
                },
              }) : current)
            }}
            onSubtitleRemovalChange={updateSubtitleRemoval}
            onSubtitleStyleChange={updateSubtitleStyle}
            onVoiceSettingsSave={updateVoiceSettings}
            onVoiceInstall={installVoice}
            onVoicePreview={(voiceId, speed) => previewFptVoice(voiceId, speed)}
            onSelectOcrRegion={openOcrRegionSelector}
            onPrepareAudio={() => {
              setJobBusy(true)
              postToHost('job:audio:prepare')
            }}
            onTranscribe={() => {
              const activeTrack = currentProject?.subtitleTracks.find((track) => track.isActive)
              if (activeTrack
                && activeTrack.source !== 'WHISPER_LOCAL'
                && (activeTrack.translatedCount > 0 || activeTrack.voicedCueCount > 0)
                && !window.confirm(
                  `Chuyển sang nhận dạng giọng nói bằng Whisper?\n\nBản dịch và giọng của “${activeTrack.displayName}” vẫn được giữ lại và có thể chọn lại sau.`,
                )) return
              setJobBusy(true)
              postToHost('job:transcribe')
            }}
            onOcr={openOcrRegionSelector}
            onPauseJob={(jobId) => {
              setJobBusy(true)
              postToHost('job:pause', { jobId })
            }}
            onResumeJob={(jobId) => {
              setJobBusy(true)
              postToHost('job:resume', { jobId })
            }}
            onRetryJob={(jobId) => {
              const failedJob = currentProject?.jobs.find((job) => job.jobId === jobId)
              if (failedJob?.jobType === 'TRANSLATE_CLOUD' || failedJob?.jobType === 'TRANSLATE_LOCAL') {
                setTranslationRetryJob(failedJob)
                return
              }
              setJobBusy(true)
              postToHost('job:retry', { jobId })
            }}
            onCancelJob={(jobId) => {
              setJobBusy(true)
              postToHost('job:cancel', { jobId })
            }}
          />
          </DockablePanel>
          <LayoutSeparator
            orientation="vertical"
            className="layout-resizer--settings-panel"
            active={workspaceLayout.settingsSeparatorVisible}
            label="Điều chỉnh chiều rộng bảng thiết lập"
            value={layoutSizes.settingsWidth}
            min={minSettingsWidth}
            max={maxSettingsWidth}
            onPointerDown={(event) => beginResize('settings', event)}
            onKeyDown={(event) => resizeWithKeyboard('settings', event)}
          />
          <DockablePanel panelId="preview" title="Xem trước video" defaultWidth={900} defaultHeight={680} onDetachedChange={handlePanelDetachedChange}>
          <PreviewPanel
            video={video}
            busy={subtitleBusy || jobBusy}
            playing={playing}
            currentTime={currentTime}
            playbackRate={playbackRate}
            originalAudioEnabled={audioSettings.originalAudioEnabled && sourceAudioAvailable}
            sourceVolume={audioSettings.originalAudioVolumePercent}
            voiceAudioEnabled={audioSettings.vietnameseVoiceEnabled && voicePreviewAvailable}
            voiceVolume={audioSettings.vietnameseVoiceVolumePercent}
            voicePlaybackUrl={currentProject?.voicePlaybackUrl ?? null}
            backgroundMusic={currentProject?.backgroundMusic ?? null}
            backgroundMusicEnabled={backgroundMusicSettings.enabled}
            backgroundMusicVolume={backgroundMusicSettings.volumePercent}
            backgroundMusicLoopEnabled={backgroundMusicSettings.loopEnabled}
            backgroundMusicStartSeconds={backgroundMusicSettings.startSeconds}
            backgroundMusicTrimStartSeconds={backgroundMusicSettings.trimStartSeconds}
            backgroundMusicFadeInSeconds={backgroundMusicSettings.fadeInSeconds}
            backgroundMusicFadeOutSeconds={backgroundMusicSettings.fadeOutSeconds}
            backgroundMusicDuckingEnabled={backgroundMusicSettings.duckingEnabled}
            vietnameseSubtitlesEnabled={vietnameseSubtitlesEnabled}
            subtitleText={segments.find((segment) => (
              currentTime >= segment.start && currentTime < segment.end
            ))?.translated ?? ''}
            subtitleRemoval={subtitleRemoval}
            subtitleStyle={subtitleStyle}
            videoTransform={videoTransform}
            canPreviousCue={segments.length > 0 && segments.some((segment) => segment.start < currentTime - 0.15)}
            canNextCue={segments.length > 0 && segments.some((segment) => segment.start > currentTime + 0.15)}
            onTogglePlay={togglePlayback}
            onSeek={setCurrentTime}
            onPreviousCue={() => {
              const previous = [...segments].reverse().find((segment) => segment.start < currentTime - 0.15) ?? segments[0]
              if (!previous) return
              setSelectedSegmentId(previous.id)
              setCurrentTime(previous.start)
              setTimelineFocusRequest((current) => ({
                sequence: (current?.sequence ?? 0) + 1,
                timeSeconds: previous.start,
              }))
            }}
            onNextCue={() => {
              const next = segments.find((segment) => segment.start > currentTime + 0.15) ?? segments.at(-1)
              if (!next) return
              setSelectedSegmentId(next.id)
              setCurrentTime(next.start)
              setTimelineFocusRequest((current) => ({
                sequence: (current?.sequence ?? 0) + 1,
                timeSeconds: next.start,
              }))
            }}
            onTimeUpdate={setCurrentTime}
            onPlaybackStateChange={handlePlaybackStateChange}
            onPlaybackEnded={() => {
              setPlaybackActive(false)
              setPlaying(false)
            }}
            onPlaybackError={handlePlaybackError}
            onVoicePlaybackError={handleVoicePlaybackError}
            onBackgroundMusicPlaybackError={handleBackgroundMusicPlaybackError}
            onVietnameseSubtitlesEnabledChange={updateVietnameseSubtitlesEnabled}
            onOpenVideo={openVideo}
            onDropVideo={loadBrowserFile}
            onSubtitleRemovalChange={updateSubtitleRemoval}
            onSubtitleStyleChange={updateSubtitleStyle}
            onVideoTransformChange={updateVideoTransform}
          />
          </DockablePanel>
          <LayoutSeparator
            orientation="vertical"
            className="layout-resizer--subtitles-panel"
            active={workspaceLayout.subtitlesSeparatorVisible}
            label="Điều chỉnh chiều rộng danh sách phụ đề"
            value={layoutSizes.subtitleWidth}
            min={minSubtitleWidth}
            max={maxSubtitleWidth}
            onPointerDown={(event) => beginResize('subtitles', event)}
            onKeyDown={(event) => resizeWithKeyboard('subtitles', event)}
          />
          <DockablePanel panelId="subtitles" title="Phụ đề và thuộc tính" defaultWidth={560} defaultHeight={720} onDetachedChange={handlePanelDetachedChange}>
          <SubtitlePanel
            key={currentProject?.projectId ?? 'empty-project'}
            projectKey={currentProject?.projectId ?? 'empty-project'}
            segments={segments}
            tracks={currentProject?.subtitleTracks ?? []}
            activeTrackId={currentProject?.activeSubtitleTrackId ?? null}
            selectedId={selectedSegmentId}
            onSelect={(id) => {
              setSelectedSegmentId(id)
              const segment = segments.find((item) => item.id === id)
              if (segment) {
                setCurrentTime(segment.start)
                setTimelineFocusRequest((current) => ({
                  sequence: (current?.sequence ?? 0) + 1,
                  timeSeconds: segment.start,
                }))
              }
            }}
            busy={subtitleBusy || jobBusy}
            onImportSrt={() => {
              setSubtitleBusy(true)
              postToHost('subtitle:import:srt')
            }}
            onExportSrt={() => {
              setSubtitleBusy(true)
              postToHost('subtitle:export:srt')
            }}
            onTranslate={() => {
              setJobBusy(true)
              postToHost('job:translate')
            }}
            onSynthesizeVoice={() => {
              openVoiceSelection()
            }}
            onActivateTrack={(trackId) => {
              const target = currentProject?.subtitleTracks.find((track) => track.trackId === trackId)
              const current = currentProject?.subtitleTracks.find((track) => track.isActive)
              if (!target || target.trackId === current?.trackId) return
              const confirmed = window.confirm(
                `Chuyển sang “${target.displayName}”?\n\nBản dịch và giọng của “${current?.displayName ?? 'nguồn hiện tại'}” vẫn được giữ lại, nhưng chỉ dữ liệu thuộc nguồn mới được hiển thị và dùng để xuất video.`,
              )
              if (!confirmed) return
              setSubtitleBusy(true)
              postToHost('subtitle-track:activate', { trackId })
            }}
            onUpdateSegment={updateSubtitleSegment}
            voices={currentProject?.settings.voice.voices ?? []}
            onUpdateVoice={updateSubtitleVoice}
          />
          </DockablePanel>
        </div>

        <LayoutSeparator
          orientation="horizontal"
          className="layout-resizer--timeline-panel"
          active={!timelinePanelDetached}
          label="Điều chỉnh chiều cao timeline"
          value={layoutSizes.timelineHeight}
          min={minTimelineHeight}
          max={Math.max(minTimelineHeight, window.innerHeight - minWorkspaceHeight)}
          onPointerDown={(event) => beginResize('timeline', event)}
          onKeyDown={(event) => resizeWithKeyboard('timeline', event)}
        />

        <DockablePanel panelId="timeline" title="Timeline" defaultWidth={1180} defaultHeight={460} onDetachedChange={handlePanelDetachedChange}>
        <Timeline
          key={currentProject?.projectId ?? 'empty-project'}
          projectKey={currentProject?.projectId ?? 'empty-project'}
          video={video}
          flipHorizontal={videoTransform.flipHorizontal}
          flipVertical={videoTransform.flipVertical}
          segments={segments}
          playing={playing}
          playbackActive={video?.playbackUrl ? playbackActive : playing}
          currentTime={currentTime}
          playbackRate={playbackRate}
          sourceAudioEnabled={audioSettings.originalAudioEnabled}
          sourceVolume={audioSettings.originalAudioVolumePercent}
          sourceAudioAvailable={sourceAudioAvailable}
          voiceAudioEnabled={audioSettings.vietnameseVoiceEnabled}
          voiceVolume={audioSettings.vietnameseVoiceVolumePercent}
          voiceAudioAvailable={voicePreviewAvailable}
          voiceAudioStale={currentProject?.voicePlaybackStale ?? false}
          backgroundMusic={currentProject?.backgroundMusic ?? null}
          backgroundMusicEnabled={backgroundMusicSettings.enabled}
          backgroundMusicVolume={backgroundMusicSettings.volumePercent}
          backgroundMusicLoopEnabled={backgroundMusicSettings.loopEnabled}
          backgroundMusicStartSeconds={backgroundMusicSettings.startSeconds}
          backgroundMusicTrimStartSeconds={backgroundMusicSettings.trimStartSeconds}
          backgroundMusicFadeInSeconds={backgroundMusicSettings.fadeInSeconds}
          backgroundMusicFadeOutSeconds={backgroundMusicSettings.fadeOutSeconds}
          backgroundMusicDuckingEnabled={backgroundMusicSettings.duckingEnabled}
          vietnameseSubtitlesEnabled={vietnameseSubtitlesEnabled}
          onToggleVietnameseSubtitles={() => updateVietnameseSubtitlesEnabled(!vietnameseSubtitlesEnabled)}
          selectedId={selectedSegmentId}
          focusRequest={timelineFocusRequest}
          busy={subtitleBusy || jobBusy || backgroundMusicBusy}
          onTogglePlay={togglePlayback}
          onSeek={setCurrentTime}
          onPlaybackRateChange={setPlaybackRate}
          onToggleSourceAudio={() => updateAudioSettings({
            ...audioSettings,
            originalAudioEnabled: !audioSettings.originalAudioEnabled,
          }, true)}
          onSourceVolumeChange={(volume) => updateAudioSettings({
            ...audioSettings,
            originalAudioVolumePercent: volume,
          })}
          onToggleVoiceAudio={() => updateAudioSettings({
            ...audioSettings,
            vietnameseVoiceEnabled: !audioSettings.vietnameseVoiceEnabled,
          }, true)}
          onVoiceVolumeChange={(volume) => updateAudioSettings({
            ...audioSettings,
            vietnameseVoiceVolumePercent: volume,
          })}
          onSelectBackgroundMusic={() => {
            if (!hasNativeHost()) {
              notify('Chỉ dùng trong ứng dụng', 'Hãy mở bản desktop để chọn file nhạc nền.', 'warning')
              return
            }
            setBackgroundMusicBusy(true)
            postToHost('background-music:select')
          }}
          onRemoveBackgroundMusic={() => {
            if (backgroundMusicSettingsSaveTimer.current !== null) {
              window.clearTimeout(backgroundMusicSettingsSaveTimer.current)
              backgroundMusicSettingsSaveTimer.current = null
            }
            setBackgroundMusicBusy(true)
            postToHost('background-music:remove')
          }}
          onBackgroundMusicSettingsChange={updateBackgroundMusicSettings}
          onSelectSegment={setSelectedSegmentId}
          onUpdateSegment={updateSubtitleSegment}
          onUpdateVoiceBoundary={(previousCueId, nextCueId, mode) => {
            setSubtitleBusy(true)
            postToHost('timeline:voice-boundary:update', {
              previousCueId,
              nextCueId,
              mode,
            })
          }}
          onSplitCue={(id, positionSeconds) => {
            const segment = segments.find((item) => item.id === id)
            if (!segment) return
            setSubtitleBusy(true)
            postToHost('timeline:split', { cueId: segment.cueId, positionSeconds })
          }}
          onAlignCue={(id, positionSeconds) => {
            const segment = segments.find((item) => item.id === id)
            if (!segment) return
            setSubtitleBusy(true)
            postToHost('timeline:align', { cueId: segment.cueId, positionSeconds })
          }}
          onDuplicateCue={(id) => {
            const segment = segments.find((item) => item.id === id)
            if (!segment) return
            setSubtitleBusy(true)
            postToHost('timeline:duplicate', { cueId: segment.cueId })
          }}
          onDeleteCue={(id) => {
            const segment = segments.find((item) => item.id === id)
            if (!segment) return
            setSelectedSegmentId(null)
            setSubtitleBusy(true)
            postToHost('timeline:delete', { cueId: segment.cueId })
          }}
          onNotify={notify}
        />
        </DockablePanel>
        </main>
        </EditorErrorBoundary>
      )}
      </div>

      <input
        ref={fileInputRef}
        className="visually-hidden"
        type="file"
        accept="video/mp4,video/x-matroska,video/quicktime,video/webm"
        tabIndex={-1}
        onChange={(event) => {
          const file = event.target.files?.[0]
          if (file) loadBrowserFile(file)
          event.target.value = ''
        }}
      />

      <OcrRegionSelector
        open={ocrRegionSelectorOpen}
        video={video}
        initialRegion={ocrRegion}
        initialTime={currentTime}
        videoTransform={videoTransform}
        previewBusy={ocrPreviewBusy}
        canStart={canStartOcrJob}
        previewResult={ocrPreviewResult}
        previewError={ocrPreviewError}
        onPreview={requestOcrPreview}
        onCancel={() => {
          ocrPreviewRequestRef.current = null
          setOcrRegionSelectorOpen(false)
          setOcrPreviewBusy(false)
          setOcrPreviewResult(null)
          setOcrPreviewError(null)
        }}
        onSave={(region) => {
          updateOcrRegion(region)
          setOcrRegionSelectorOpen(false)
          setOcrPreviewResult(null)
          setOcrPreviewError(null)
          notify('Đã lưu vùng OCR', 'Lần quét OCR tiếp theo sẽ chỉ xử lý phần khung đã chọn.', 'success')
        }}
        onStart={(region) => {
          if (!canStartOcrJob) return
          const activeTrack = currentProject?.subtitleTracks.find((track) => track.isActive)
          if (activeTrack
            && activeTrack.source !== 'PADDLE_OCR_LOCAL'
            && (activeTrack.translatedCount > 0 || activeTrack.voicedCueCount > 0)
            && !window.confirm(
              `Chuyển sang nhận dạng phụ đề cứng bằng OCR?\n\nBản dịch và giọng của “${activeTrack.displayName}” vẫn được giữ lại và có thể chọn lại sau. OCR chỉ tạo transcript mới, chưa dịch sang tiếng Việt.`,
            )) return
          const normalized = normalizeOcrRegion(region)
          updateOcrRegion(normalized, false)
          ocrPreviewRequestRef.current = null
          setOcrRegionSelectorOpen(false)
          setOcrPreviewBusy(false)
          setOcrPreviewResult(null)
          setOcrPreviewError(null)
          setJobBusy(true)
          postToHost('job:ocr', { ocrRegion: normalized })
        }}
      />

      <ProjectDialog
        open={projectDialogOpen}
        projects={projects}
        currentProject={currentProject}
        busy={projectBusy}
        error={projectError}
        onClose={() => {
          if (!projectBusy) setProjectDialogOpen(false)
        }}
        onCreate={(name) => {
          startProjectOperation('project:create', { name })
        }}
        onCreateWithVideo={createProjectWithVideo}
        onOpen={(projectId) => {
          startProjectOperation('project:open', { projectId })
        }}
        onRename={(name) => {
          startProjectOperation('project:rename', { name })
        }}
      />

      {purchaseCheckout ? (
        <PurchasePaymentModal
          checkout={purchaseCheckout}
          pollPending={purchasePollPending}
          error={purchaseError}
          onPoll={pollPurchaseStatus}
          onClose={() => {
            if (purchaseCheckout.isPaid
              || purchaseCheckout.isExpired
              || parseServerUtcTimestamp(purchaseCheckout.expiresAtUtc) <= Date.now()) {
              purchaseAttempt.current = null
            }
            setPurchaseCheckout(null)
            setPurchasePollPending(false)
            setPurchaseError(null)
          }}
        />
      ) : null}

      <FfmpegSetupDialog
        open={ffmpegDialogOpen}
        status={ffmpegStatus}
        progress={ffmpegProgress}
        error={ffmpegError}
        pendingFileName={ffmpegPendingFileName}
        force={ffmpegForce}
        onInstall={() => {
          setFfmpegError(null)
          postToHost('ffmpeg:install', { force: ffmpegForce })
        }}
        onSelectFolder={() => postToHost('ffmpeg:folder:select')}
        onCancel={() => {
          postToHost('ffmpeg:install:cancel')
          setFfmpegDialogOpen(false)
          setFfmpegError(null)
        }}
      />

      <ImportVideoDialog
        open={importDialogOpen}
        onClose={() => setImportDialogOpen(false)}
        onContinue={(mode) => {
          setImportDialogOpen(false)
          postToHost('video:open', { mode })
        }}
      />

      <ImportProgress
        state={importState}
        onCancel={() => postToHost('video:import:cancel')}
      />

      <TranslationRetryDialog
        open={translationRetryJob !== null}
        errorMessage={translationRetryJob?.errorMessage}
        completedCues={translationRetryJob?.translationMetrics?.completedCues}
        totalPendingCues={translationRetryJob?.translationMetrics?.totalPendingCues}
        onClose={() => setTranslationRetryJob(null)}
        onSelect={(translationMode) => {
          const jobId = translationRetryJob?.jobId
          setTranslationRetryJob(null)
          if (!jobId) return
          setJobBusy(true)
          postToHost('job:retry', { jobId, translationMode })
        }}
      />

      <ApiErrorDialog
        open={apiError !== null}
        provider={apiError?.provider ?? 'dịch vụ AI cloud'}
        code={apiError?.code ?? 'TRANSLATION_PROVIDER_ERROR'}
        message={apiError?.message ?? 'Không thể kết nối dịch vụ dịch cloud.'}
        onClose={() => setApiError(null)}
      />

      <VoiceSelectionDialog
        open={voiceSelectionOpen}
        settings={currentProject?.settings.voice ?? null}
        busy={projectBusy || jobBusy}
        previewBusy={voicePreviewBusy}
        previewAudioDataUrl={voicePreviewDataUrl}
        downloadPercent={modelDownloadPercent}
        downloadMessage={modelDownloadMessage}
        onClose={() => {
          if (!projectBusy && !jobBusy && !voicePreviewBusy) {
            setVoiceSelectionOpen(false)
            setVoicePreviewDataUrl(null)
          }
        }}
        onInstall={installVoice}
        onPreview={previewFptVoice}
        onConfirm={startVoiceSynthesis}
      />

      <AiStorageDialog
        selection={aiStorageSelection}
        busy={aiStorageProgress !== null}
        progress={aiStorageProgress}
        onClose={() => {
          if (!projectBusy) {
            setAiStorageSelection(null)
            setAiStorageProgress(null)
          }
        }}
        onConfirm={(migrateExisting) => {
          if (!aiStorageSelection || projectBusy) return
          setProjectBusy(true)
          setAiStorageProgress({
            percent: 0,
            message: 'Đang kiểm tra thư mục và dung lượng trống.',
          })
          postToHost('ai-storage:change', {
            destinationPath: aiStorageSelection.destinationPath,
            migrateExisting,
          })
        }}
      />

      {updateUi}

      <div className="toast-region" aria-live="polite" aria-atomic="false">
        {toasts.map((toast) => (
          <div key={toast.id} className={`toast toast--${toast.tone ?? 'info'}`}>
            <span className="toast__icon">
              {toast.tone === 'success' ? <CheckCircle2 size={18} /> : null}
              {toast.tone === 'warning' ? <TriangleAlert size={18} /> : null}
              {!toast.tone || toast.tone === 'info' ? <Info size={18} /> : null}
            </span>
            <span className="toast__copy">
              <strong>{toast.title}</strong>
              <span>{toast.description}</span>
            </span>
            <button
              type="button"
              aria-label="Đóng thông báo"
              onClick={() => setToasts((current) => current.filter((item) => item.id !== toast.id))}
            >
              <X size={15} />
            </button>
          </div>
        ))}
      </div>
    </div>
  )
}

export default App
