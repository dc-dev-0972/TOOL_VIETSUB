import { useCallback, useEffect, useMemo, useRef, useState, type RefObject } from 'react'
import {
  AudioLines,
  Captions,
  Check,
  ChevronDown,
  CircleAlert,
  Clock3,
  Download,
  FileText,
  FileUp,
  Filter,
  Gauge,
  MessageSquareText,
  Pencil,
  Search,
  SlidersHorizontal,
  Sparkles,
  WandSparkles,
  X,
} from 'lucide-react'
import { formatClock } from '../lib/format'
import { getVirtualRowRange, updateVirtualViewport } from '../lib/longFormVirtualization'
import {
  createPanelViewKey,
  readPanelViewState,
  usePanelViewStateCapture,
  usePersistentScrollPosition,
  writePanelViewState,
} from '../lib/panelViewState'
import type { SubtitleSegment, SubtitleTrackInfo, VoiceInfo } from '../types'
import { IconButton, OptionPickerField, SegmentTab } from './Ui'

type SubtitleFilter = 'all' | 'untranslated' | 'review' | 'missing-audio' | 'invalid-translation' | 'voice-timing'

type SubtitleViewState = {
  tab: 'subtitles' | 'properties'
  filter: SubtitleFilter
  query: string
}

type SubtitlePanelProps = {
  projectKey?: string
  segments: SubtitleSegment[]
  tracks: SubtitleTrackInfo[]
  activeTrackId: string | null
  selectedId: number | null
  onSelect: (id: number) => void
  busy: boolean
  onImportSrt: () => void
  onExportSrt: () => void
  onTranslate: () => void
  onSynthesizeVoice: () => void
  onActivateTrack: (trackId: string) => void
  onUpdateSegment: (cueId: string, original: string, translated: string) => void
  voices: VoiceInfo[]
  onUpdateVoice: (cueId: string, speaker: string, voiceId: string | null) => void
}

const statusLabels: Record<SubtitleSegment['status'], string> = {
  translated: 'Đã dịch',
  review: 'Cần chú ý',
  'missing-audio': 'Thiếu audio',
  'invalid-translation': 'Lỗi dịch',
}

export function SubtitlePanel({
  projectKey = 'workspace',
  segments,
  tracks,
  activeTrackId,
  selectedId,
  onSelect,
  busy,
  onImportSrt,
  onExportSrt,
  onTranslate,
  onSynthesizeVoice,
  onActivateTrack,
  onUpdateSegment,
  voices,
  onUpdateVoice,
}: SubtitlePanelProps) {
  const subtitleViewKey = createPanelViewKey('subtitles', projectKey)
  const initialViewState = readPanelViewState<Partial<SubtitleViewState>>(subtitleViewKey, {})
  const [tab, setTab] = useState<'subtitles' | 'properties'>(initialViewState.tab ?? 'subtitles')
  const [filter, setFilter] = useState<SubtitleFilter>(initialViewState.filter ?? 'all')
  const [query, setQuery] = useState(initialViewState.query ?? '')
  const [filterOpen, setFilterOpen] = useState(false)
  const [srtMenuOpen, setSrtMenuOpen] = useState(false)
  const [draftOriginal, setDraftOriginal] = useState('')
  const [draftTranslated, setDraftTranslated] = useState('')
  const [draftSpeaker, setDraftSpeaker] = useState('speaker_1')
  const [draftVoiceId, setDraftVoiceId] = useState('')
  const subtitleBodyRef = useRef<HTMLDivElement>(null)
  const filterPopoverRef = useRef<HTMLDivElement>(null)
  const srtMenuRef = useRef<HTMLDivElement>(null)
  const propertiesPanelRef = useRef<HTMLDivElement>(null)
  const propertiesScrollKey = createPanelViewKey('subtitles', projectKey, `properties:${tab}`)
  const subtitleListScrollKey = createPanelViewKey(
    'subtitles',
    projectKey,
    `list:${filter}:${query.trim().toLocaleLowerCase('vi')}`,
  )

  usePersistentScrollPosition(propertiesPanelRef, propertiesScrollKey)

  usePanelViewStateCapture(() => {
    writePanelViewState(subtitleViewKey, { tab, filter, query } satisfies SubtitleViewState)
    if (subtitleBodyRef.current) {
      writePanelViewState(subtitleListScrollKey, subtitleBodyRef.current.scrollTop)
    }
    if (propertiesPanelRef.current) {
      writePanelViewState(propertiesScrollKey, propertiesPanelRef.current.scrollTop)
    }
  })

  useEffect(() => {
    writePanelViewState(subtitleViewKey, { tab, filter, query } satisfies SubtitleViewState)
  }, [filter, query, subtitleViewKey, tab])

  useEffect(() => {
    if (!filterOpen && !srtMenuOpen) return
    const handlePointerDown = (event: PointerEvent) => {
      const target = event.target as HTMLElement | null
      if (filterOpen && target && !filterPopoverRef.current?.contains(target)) {
        setFilterOpen(false)
      }
      if (srtMenuOpen && target && !srtMenuRef.current?.contains(target)) {
        setSrtMenuOpen(false)
      }
    }
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setFilterOpen(false)
        setSrtMenuOpen(false)
      }
    }
    document.addEventListener('pointerdown', handlePointerDown)
    window.addEventListener('keydown', handleKeyDown)
    return () => {
      document.removeEventListener('pointerdown', handlePointerDown)
      window.removeEventListener('keydown', handleKeyDown)
    }
  }, [filterOpen, srtMenuOpen])

  const visibleSegments = useMemo(() => {
    const normalizedQuery = query.trim().toLocaleLowerCase('vi')
    return segments.filter((segment) => {
      const matchesFilter =
        filter === 'all' ||
        (filter === 'untranslated'
          ? segment.translated.trim().length === 0
          : filter === 'voice-timing'
            ? segment.voiceTiming?.status === 'REVIEW_REQUIRED' || segment.voiceTiming?.status === 'INVALID'
            : segment.status === filter)
      const matchesQuery =
        !normalizedQuery ||
        segment.original.toLocaleLowerCase('vi').includes(normalizedQuery) ||
        segment.translated.toLocaleLowerCase('vi').includes(normalizedQuery)
      return matchesFilter && matchesQuery
    })
  }, [segments, filter, query])

  const selectedSegment = segments.find((segment) => segment.id === selectedId)
  const invalidTranslationCount = segments.filter(
    (segment) => segment.status === 'invalid-translation',
  ).length
  const translatedCount = segments.filter(
    (segment) => segment.translated.trim().length > 0,
  ).length
  const timingAnalyzedCount = segments.filter((segment) => segment.voiceTiming).length
  const timingPaddedCount = segments.filter(
    (segment) => segment.voiceTiming?.status === 'PADDED',
  ).length
  const timingGapFittedCount = segments.filter(
    (segment) => segment.voiceTiming?.status === 'GAP_FITTED',
  ).length
  const timingCompressedCount = segments.filter(
    (segment) => segment.voiceTiming?.status === 'COMPRESSED',
  ).length
  const timingReviewCount = segments.filter(
    (segment) => segment.voiceTiming?.status === 'REVIEW_REQUIRED' || segment.voiceTiming?.status === 'INVALID',
  ).length
  const activeTrack = tracks.find((track) => track.trackId === activeTrackId)
    ?? tracks.find((track) => track.isActive)
    ?? null
  const untranslatedCount = activeTrack
    ? Math.max(0, activeTrack.cueCount - activeTrack.translatedCount)
    : Math.max(0, segments.length - translatedCount)

  const translateLabel = invalidTranslationCount > 0
    ? `Sửa (${invalidTranslationCount})`
    : untranslatedCount > 0
      ? `Dịch (${untranslatedCount})`
      : timingReviewCount > 0
        ? `Rút gọn (${timingReviewCount})`
        : 'Dịch'

  const translateIsPrimary = segments.length > 0 && (untranslatedCount > 0 || invalidTranslationCount > 0 || translatedCount === 0)
  const voiceIsPrimary = !translateIsPrimary && translatedCount > 0 && invalidTranslationCount === 0
  const showTrackSwitcher = Boolean(
    activeTrack && (
      tracks.length > 1
      || activeTrack.latestTranslationJobStatus === 'interrupted'
      || activeTrack.voiceTimelineStale
      || (activeTrack.voicedCueCount > 0 && !activeTrack.hasVoiceTimeline)
    ),
  )

  const segmentTextDirty = Boolean(
    selectedSegment && (
      draftOriginal !== selectedSegment.original
      || draftTranslated !== selectedSegment.translated
    ),
  )
  const segmentVoiceDirty = Boolean(
    selectedSegment && (
      draftSpeaker.trim() !== (selectedSegment.speaker ?? 'speaker_1').trim()
      || draftVoiceId !== (selectedSegment.voiceId ?? '')
    ),
  )
  const canSaveProperties = Boolean(
    selectedSegment
    && !busy
    && draftOriginal.trim()
    && draftSpeaker.trim()
    && (segmentTextDirty || segmentVoiceDirty),
  )

  const handleSaveProperties = () => {
    if (!selectedSegment || !canSaveProperties) return
    if (segmentTextDirty) {
      onUpdateSegment(selectedSegment.cueId, draftOriginal, draftTranslated)
    }
    if (segmentVoiceDirty) {
      onUpdateVoice(selectedSegment.cueId, draftSpeaker.trim(), draftVoiceId || null)
    }
  }

  const handleEditSegment = (id: number) => {
    onSelect(id)
    setTab('properties')
  }

  const filterItems: Array<{ id: SubtitleFilter, label: string }> = [
    { id: 'all', label: 'Tất cả' },
    { id: 'untranslated', label: 'Chưa dịch' },
    { id: 'review', label: 'Cần chú ý' },
    { id: 'invalid-translation', label: 'Lỗi dịch' },
    { id: 'missing-audio', label: 'Thiếu audio' },
    { id: 'voice-timing', label: timingReviewCount ? `Thời lượng (${timingReviewCount})` : 'Thời lượng' },
  ]

  useEffect(() => {
    setDraftOriginal(selectedSegment?.original ?? '')
    setDraftTranslated(selectedSegment?.translated ?? '')
    setDraftSpeaker(selectedSegment?.speaker ?? 'speaker_1')
    setDraftVoiceId(selectedSegment?.voiceId ?? '')
  }, [
    selectedSegment?.cueId,
    selectedSegment?.original,
    selectedSegment?.translated,
    selectedSegment?.speaker,
    selectedSegment?.voiceId,
  ])

  return (
    <aside className="panel subtitle-panel" aria-label="Danh sách phụ đề">
      <div className="panel-mode-tabs panel-mode-tabs--right" role="tablist">
        <SegmentTab
          active={tab === 'subtitles'}
          icon={<Captions size={15} />}
          label={segments.length > 0 ? `Phụ đề (${segments.length})` : 'Phụ đề'}
          onClick={() => setTab('subtitles')}
        />
        <SegmentTab
          active={tab === 'properties'}
          icon={<SlidersHorizontal size={15} />}
          label="Thuộc tính"
          onClick={() => setTab('properties')}
        />
      </div>

      {tab === 'subtitles' ? (
        <>
          {showTrackSwitcher && activeTrack ? (
            <div className="subtitle-track-switcher">
              {tracks.length > 1 ? (
                <OptionPickerField
                  label="Nguồn"
                  inline
                  value={activeTrack.trackId}
                  disabled={busy}
                  dialogTitle="Chọn nguồn phụ đề"
                  options={tracks.map((track) => ({
                    value: track.trackId,
                    label: track.displayName,
                    description: `${track.translatedCount}/${track.cueCount} dịch · ${track.voicedCueCount}/${track.cueCount} giọng`,
                    badge: track.source === 'PADDLE_OCR_LOCAL'
                      ? 'OCR'
                      : track.source === 'WHISPER_LOCAL'
                        ? 'WHISPER'
                        : track.source === 'IMPORTED_SRT'
                          ? 'SRT'
                          : undefined,
                  }))}
                  onChange={onActivateTrack}
                />
              ) : null}
              {activeTrack.latestTranslationJobStatus === 'interrupted' ? (
                <p className="subtitle-track-notice is-warning">
                  <CircleAlert size={13} />
                  Dịch bị gián đoạn — có thể dịch tiếp.
                </p>
              ) : null}
              {activeTrack.voiceTimelineStale ? (
                <p className="subtitle-track-notice is-warning">
                  <CircleAlert size={13} />
                  Giọng đã cũ — tạo lại trước khi xuất.
                </p>
              ) : activeTrack.voicedCueCount > 0 && !activeTrack.hasVoiceTimeline ? (
                <p className="subtitle-track-notice">
                  <CircleAlert size={13} />
                  {activeTrack.voicedCueCount} câu chưa ghép timeline giọng.
                </p>
              ) : null}
            </div>
          ) : null}

          <div className="subtitle-actions subtitle-actions--studio">
            <button
              type="button"
              className={invalidTranslationCount > 0 ? 'is-warning' : translateIsPrimary ? 'is-accent' : undefined}
              onClick={onTranslate}
              disabled={busy || segments.length === 0}
              title="Dịch phụ đề sang tiếng Việt"
            >
              <WandSparkles size={13} />
              <span>{translateLabel}</span>
            </button>
            <button
              type="button"
              className={voiceIsPrimary ? 'is-accent' : undefined}
              onClick={onSynthesizeVoice}
              disabled={busy || translatedCount === 0 || invalidTranslationCount > 0}
              title={invalidTranslationCount > 0
                ? 'Cần sửa các câu lỗi dịch trước khi tạo giọng'
                : 'Tạo giọng tiếng Việt'}
            >
              <AudioLines size={13} />
              <span>Tạo giọng</span>
            </button>
            <div ref={srtMenuRef} className="subtitle-srt-menu">
              <button
                type="button"
                className={`subtitle-srt-menu__trigger${srtMenuOpen ? ' is-open' : ''}`}
                disabled={busy}
                aria-haspopup="menu"
                aria-expanded={srtMenuOpen}
                title="Nhập hoặc xuất tệp phụ đề SRT"
                onClick={() => setSrtMenuOpen((current) => !current)}
              >
                <FileText size={13} />
                <span>SRT</span>
                <ChevronDown size={12} aria-hidden="true" />
              </button>

              {srtMenuOpen ? (
                <div className="subtitle-srt-menu__popover" role="menu" aria-label="Tác vụ tệp SRT">
                  <button
                    type="button"
                    role="menuitem"
                    disabled={busy}
                    onClick={() => {
                      setSrtMenuOpen(false)
                      onImportSrt()
                    }}
                  >
                    <FileUp size={13} />
                    <span>Nhập SRT</span>
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    disabled={busy || segments.length === 0}
                    onClick={() => {
                      setSrtMenuOpen(false)
                      onExportSrt()
                    }}
                  >
                    <Download size={13} />
                    <span>Xuất SRT</span>
                  </button>
                </div>
              ) : null}
            </div>
          </div>

          <div ref={subtitleBodyRef} className="subtitle-panel__body">
            <div className="search-row">
              <label className="search-box">
                <Search size={14} />
                <input
                  type="search"
                  value={query}
                  placeholder="Tìm phụ đề..."
                  aria-label="Tìm trong phụ đề"
                  onChange={(event) => setQuery(event.target.value)}
                />
                {query ? (
                  <button
                    type="button"
                    className="search-box__clear"
                    aria-label="Xóa tìm kiếm"
                    onClick={() => setQuery('')}
                  >
                    <X size={12} />
                  </button>
                ) : null}
              </label>

              <div ref={filterPopoverRef} className="subtitle-filter-menu">
                <IconButton
                  label="Lọc danh sách phụ đề"
                  size="small"
                  active={filterOpen || filter !== 'all'}
                  className="subtitle-filter-menu__trigger"
                  aria-haspopup="menu"
                  aria-expanded={filterOpen}
                  onClick={() => setFilterOpen((current) => !current)}
                >
                  <Filter size={14} />
                  {filter !== 'all' ? <span className="header-home-filter__dot" aria-hidden="true" /> : null}
                </IconButton>

                {filterOpen ? (
                  <div className="subtitle-filter-menu__popover" role="menu" aria-label="Lọc phụ đề">
                    {filterItems.map((item) => {
                      const selected = filter === item.id
                      return (
                        <button
                          key={item.id}
                          type="button"
                          role="menuitemradio"
                          aria-checked={selected}
                          className={selected ? 'is-selected' : ''}
                          onClick={() => {
                            setFilter(item.id)
                            setFilterOpen(false)
                          }}
                        >
                          <span>{item.label}</span>
                          {selected ? <Check size={13} /> : null}
                        </button>
                      )
                    })}
                  </div>
                ) : null}
              </div>
            </div>

            {timingAnalyzedCount > 0 && timingReviewCount > 0 ? (
              <div className="voice-timing-summary has-errors">
                <div className="voice-timing-summary__metrics">
                  <span><b>{timingPaddedCount}</b> nghỉ</span>
                  <span><b>{timingGapFittedCount}</b> mượn</span>
                  <span><b>{timingCompressedCount}</b> nén</span>
                  <span className="is-error"><b>{timingReviewCount}</b> cảnh báo</span>
                </div>
              </div>
            ) : null}

            <VirtualizedSubtitleList
              segments={visibleSegments}
              totalSegmentCount={segments.length}
              selectedId={selectedId}
              scrollHostRef={subtitleBodyRef}
              scrollStorageKey={subtitleListScrollKey}
              onSelect={onSelect}
              onEdit={handleEditSegment}
            />
          </div>
        </>
      ) : (
        <div ref={propertiesPanelRef} className="properties-panel">
          {selectedSegment ? (
            <>
              <div className="properties-title">
                <span className="properties-icon"><Sparkles size={14} /></span>
                <div className="properties-title__copy">
                  <strong>Câu #{String(selectedSegment.id).padStart(2, '0')}</strong>
                  <small>{formatClock(selectedSegment.start)} — {formatClock(selectedSegment.end)}</small>
                </div>
                <button
                  type="button"
                  className="properties-back-btn"
                  onClick={() => setTab('subtitles')}
                >
                  Danh sách
                </button>
              </div>
              {selectedSegment.voiceTiming ? (
                <div className={`voice-timing-detail voice-timing-detail--${selectedSegment.voiceTiming.severity.toLowerCase()}`}>
                  <div><Gauge size={14} /><strong>Thời lượng giọng</strong></div>
                  <dl>
                    <div><dt>Gốc</dt><dd>{selectedSegment.voiceTiming.sourceDurationSeconds.toFixed(2)}s</dd></div>
                    <div><dt>Mục tiêu</dt><dd>{selectedSegment.voiceTiming.targetDurationSeconds.toFixed(2)}s</dd></div>
                    <div><dt>Tốc độ</dt><dd>{selectedSegment.voiceTiming.appliedTempo?.toFixed(2) ?? selectedSegment.voiceTiming.requiredTempo.toFixed(2)}x</dd></div>
                    <div><dt>Mượn</dt><dd>{selectedSegment.voiceTiming.borrowedGapSeconds.toFixed(2)}s</dd></div>
                  </dl>
                  {selectedSegment.voiceTiming.suggestedMaximumCharacters ? (
                    <small>Gợi ý ≤ {selectedSegment.voiceTiming.suggestedMaximumCharacters} ký tự.</small>
                  ) : null}
                </div>
              ) : null}
              <label>
                <span>Gốc</span>
                <textarea
                  value={draftOriginal}
                  rows={3}
                  disabled={busy}
                  onChange={(event) => setDraftOriginal(event.target.value)}
                />
              </label>
              <label>
                <span className="properties-panel__label-row">
                  <span>Tiếng Việt</span>
                  <small>{draftTranslated.trim().length} ký tự</small>
                </span>
                <textarea
                  value={draftTranslated}
                  rows={4}
                  disabled={busy}
                  onChange={(event) => setDraftTranslated(event.target.value)}
                />
              </label>
              <label>
                <span>Nhân vật</span>
                <input
                  type="text"
                  value={draftSpeaker}
                  maxLength={80}
                  disabled={busy}
                  onChange={(event) => setDraftSpeaker(event.target.value)}
                />
              </label>
              <div className="properties-panel__voice-field">
                <OptionPickerField
                  label="Giọng riêng"
                  value={draftVoiceId}
                  disabled={busy || voices.length === 0}
                  dialogTitle="Chọn giọng riêng"
                  searchable={voices.length > 8}
                  searchPlaceholder="Tìm giọng..."
                  options={[
                    { value: '', label: 'Theo mặc định', badge: 'MẶC ĐỊNH' },
                    ...voices.map((voice) => ({
                      value: voice.voiceId,
                      label: voice.displayName,
                      description: `${voice.gender} · ${voice.region}`,
                      meta: voice.style,
                      badge: voice.isCloud ? 'CLOUD' : 'LOCAL',
                    })),
                  ]}
                  onChange={setDraftVoiceId}
                />
              </div>
              <button
                type="button"
                className="save-segment-button"
                disabled={!canSaveProperties}
                onClick={handleSaveProperties}
              >
                {busy ? 'Đang lưu…' : segmentTextDirty || segmentVoiceDirty ? 'Lưu thay đổi' : 'Đã lưu'}
              </button>
            </>
          ) : (
            <div className="empty-subtitles">
              <span><SlidersHorizontal size={22} /></span>
              <strong>Chưa chọn câu phụ đề</strong>
            </div>
          )}
        </div>
      )}
    </aside>
  )
}

const subtitleRowHeight = 76

type VirtualizedSubtitleListProps = {
  segments: SubtitleSegment[]
  totalSegmentCount: number
  selectedId: number | null
  scrollHostRef: RefObject<HTMLDivElement | null>
  scrollStorageKey: string
  onSelect: (id: number) => void
  onEdit: (id: number) => void
}

function VirtualizedSubtitleList({
  segments,
  totalSegmentCount,
  selectedId,
  scrollHostRef,
  scrollStorageKey,
  onSelect,
  onEdit,
}: VirtualizedSubtitleListProps) {
  const [viewport, setViewport] = useState({ scrollTop: 0, height: 600 })
  const listRef = useRef<HTMLDivElement>(null)
  const animationFrameRef = useRef<number | null>(null)
  const pendingScrollTopRef = useRef(0)
  const previousSelectedIdRef = useRef<number | null>(selectedId)

  usePersistentScrollPosition(scrollHostRef, scrollStorageKey)

  const scheduleMeasurement = useCallback((scrollTop?: number) => {
    const list = listRef.current
    const scrollHost = scrollHostRef.current
    if (!list || !scrollHost) return
    const hostBounds = scrollHost.getBoundingClientRect()
    const listTop = list.getBoundingClientRect().top - hostBounds.top + scrollHost.scrollTop
    pendingScrollTopRef.current = scrollTop ?? Math.max(0, scrollHost.scrollTop - listTop)
    if (animationFrameRef.current !== null) return
    animationFrameRef.current = window.requestAnimationFrame(() => {
      animationFrameRef.current = null
      const currentScrollHost = scrollHostRef.current
      if (!currentScrollHost) return
      setViewport((current) => updateVirtualViewport(
        current,
        pendingScrollTopRef.current,
        currentScrollHost.clientHeight,
        subtitleRowHeight,
      ))
    })
  }, [scrollHostRef])

  useEffect(() => {
    const list = listRef.current
    const scrollHost = scrollHostRef.current
    if (!list || !scrollHost) return
    const handleScroll = () => scheduleMeasurement()
    scheduleMeasurement()
    const observer = new ResizeObserver(() => scheduleMeasurement())
    observer.observe(scrollHost)
    observer.observe(list)
    scrollHost.addEventListener('scroll', handleScroll, { passive: true })
    return () => {
      observer.disconnect()
      scrollHost.removeEventListener('scroll', handleScroll)
      if (animationFrameRef.current !== null) {
        window.cancelAnimationFrame(animationFrameRef.current)
        animationFrameRef.current = null
      }
    }
  }, [scheduleMeasurement])

  useEffect(() => {
    const list = listRef.current
    const scrollHost = scrollHostRef.current
    const selectionChanged = previousSelectedIdRef.current !== selectedId
    previousSelectedIdRef.current = selectedId

    if (!list || !scrollHost || selectedId === null || !selectionChanged) return
    const index = segments.findIndex((segment) => segment.id === selectedId)
    if (index < 0) return
    const hostBounds = scrollHost.getBoundingClientRect()
    const listTop = list.getBoundingClientRect().top - hostBounds.top + scrollHost.scrollTop
    const top = listTop + index * subtitleRowHeight
    const bottom = top + subtitleRowHeight
    if (top < scrollHost.scrollTop || bottom > scrollHost.scrollTop + scrollHost.clientHeight) {
      scrollHost.scrollTop = Math.max(
        0,
        top - scrollHost.clientHeight / 2 + subtitleRowHeight / 2,
      )
      scheduleMeasurement()
    }
  }, [selectedId, segments, scheduleMeasurement, scrollHostRef])

  const virtualRange = useMemo(() => getVirtualRowRange(
    segments.length,
    viewport.scrollTop,
    viewport.height,
    subtitleRowHeight,
  ), [segments.length, viewport])
  const virtualSegments = segments.slice(virtualRange.startIndex, virtualRange.endIndex)

  return (
    <div
      ref={listRef}
      className={`subtitle-list ${segments.length > 0 ? 'is-virtualized' : ''}`}
      aria-live="polite"
    >
      {totalSegmentCount === 0 ? (
        <div className="empty-subtitles">
          <span><MessageSquareText size={22} /></span>
          <strong>Chưa có phụ đề</strong>
        </div>
      ) : segments.length === 0 ? (
        <div className="empty-subtitles empty-subtitles--compact">
          <span><Search size={20} /></span>
          <strong>Không có kết quả</strong>
        </div>
      ) : (
        <div
          className="subtitle-list__virtual-space"
          style={{ height: `${virtualRange.totalHeightPixels}px` }}
        >
          <div
            className="subtitle-list__virtual-window"
            style={{ transform: `translateY(${virtualRange.offsetPixels}px)` }}
          >
            {virtualSegments.map((segment) => {
              const statusTitle = segment.translationWarnings?.length
                ? `${statusLabels[segment.status]}: ${segment.translationWarnings.join(', ')}`
                : statusLabels[segment.status]
              return (
                <div
                  key={segment.id}
                  role="button"
                  tabIndex={0}
                  className={`subtitle-card ${selectedId === segment.id ? 'is-selected' : ''}`}
                  onClick={() => onSelect(segment.id)}
                  onDoubleClick={() => onEdit(segment.id)}
                  onKeyDown={(event) => {
                    if (event.key === 'Enter' || event.key === ' ') {
                      event.preventDefault()
                      onSelect(segment.id)
                    }
                  }}
                >
                  <span className="subtitle-card__index">{String(segment.id).padStart(2, '0')}</span>
                  <span className="subtitle-card__content">
                    <span className="subtitle-card__meta">
                      <span className="subtitle-card__time-wrap">
                        <time>{formatClock(segment.start)} → {formatClock(segment.end)}</time>
                        <span
                          className={`subtitle-card__dot subtitle-card__dot--${segment.status}`}
                          title={statusTitle}
                          aria-label={statusTitle}
                        />
                      </span>
                      {segment.voiceTiming && (segment.voiceTiming.status === 'REVIEW_REQUIRED' || segment.voiceTiming.status === 'INVALID') ? (
                        <span
                          className={`voice-timing-badge voice-timing-badge--${segment.voiceTiming.status.toLowerCase().replace('_', '-')}`}
                          title={segment.voiceTiming.message}
                        >
                          {segment.voiceTiming.status === 'INVALID' ? <CircleAlert size={10} /> : <Gauge size={10} />}
                          {formatVoiceTimingBadge(segment.voiceTiming)}
                        </span>
                      ) : segment.voiceTiming && segment.voiceTiming.status !== 'NATURAL' ? (
                        <span
                          className={`voice-timing-badge voice-timing-badge--${segment.voiceTiming.status.toLowerCase().replace('_', '-')}`}
                          title={segment.voiceTiming.message}
                        >
                          {segment.voiceTiming.status === 'PADDED' ? <Clock3 size={10} /> : <Gauge size={10} />}
                          {formatVoiceTimingBadge(segment.voiceTiming)}
                        </span>
                      ) : null}
                    </span>
                    <span className="subtitle-original" title={segment.original}>{segment.original}</span>
                    <span className="subtitle-translated" title={segment.translated || undefined}>
                      {segment.translated || 'Chưa dịch'}
                    </span>
                  </span>
                  <button
                    type="button"
                    className="subtitle-card__edit"
                    aria-label={`Sửa câu ${segment.id}`}
                    title="Sửa câu phụ đề"
                    onClick={(event) => {
                      event.stopPropagation()
                      onEdit(segment.id)
                    }}
                  >
                    <Pencil size={13} />
                  </button>
                </div>
              )
            })}
          </div>
        </div>
      )}
    </div>
  )
}

function formatVoiceTimingBadge(timing: NonNullable<SubtitleSegment['voiceTiming']>) {
  if (timing.status === 'PADDED') return `+${timing.paddingSeconds.toFixed(1)}s`
  if (timing.status === 'GAP_FITTED') return `Mượn ${timing.borrowedGapSeconds.toFixed(1)}s`
  if (timing.status === 'COMPRESSED') return `${timing.appliedTempo?.toFixed(2)}x`
  if (timing.status === 'REVIEW_REQUIRED') return `Quá dài ${timing.requiredTempo.toFixed(2)}x`
  if (timing.status === 'INVALID') return 'Lỗi'
  return '1.0x'
}
