import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent as ReactKeyboardEvent,
  type PointerEvent as ReactPointerEvent,
} from 'react'
import {
  Check,
  ChevronLeft,
  ChevronRight,
  LoaderCircle,
  RotateCcw,
  ScanLine,
  X,
} from 'lucide-react'
import {
  defaultOcrRegion,
  mirrorOcrRegion,
  moveOcrRegion,
  normalizeOcrRegion,
  resizeOcrRegion,
  type OcrResizeHandle,
} from '../lib/ocrRegion'
import type {
  OcrPreviewResult,
  OcrRegion,
  VideoInfo,
  VideoTransformSettings,
} from '../types'

type OcrRegionSelectorProps = {
  open: boolean
  video: VideoInfo | null
  initialRegion: OcrRegion
  initialTime: number
  videoTransform: VideoTransformSettings
  previewBusy: boolean
  canStart: boolean
  previewResult: OcrPreviewResult | null
  previewError: string | null
  onPreview: (timeSeconds: number, region: OcrRegion) => void
  onCancel: () => void
  onSave: (region: OcrRegion) => void
  onStart: (region: OcrRegion) => void
}

type Interaction = {
  mode: 'move' | 'resize'
  handle?: OcrResizeHandle
  clientX: number
  clientY: number
  region: OcrRegion
}

const resizeHandles: OcrResizeHandle[] = ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w']

function formatTime(seconds: number) {
  const normalized = Math.max(0, Math.floor(seconds))
  const hours = Math.floor(normalized / 3600)
  const minutes = Math.floor((normalized % 3600) / 60)
  const remaining = normalized % 60
  return hours > 0
    ? `${hours.toString().padStart(2, '0')}:${minutes.toString().padStart(2, '0')}:${remaining.toString().padStart(2, '0')}`
    : `${minutes.toString().padStart(2, '0')}:${remaining.toString().padStart(2, '0')}`
}

export function OcrRegionSelector({
  open,
  video,
  initialRegion,
  initialTime,
  videoTransform,
  previewBusy,
  canStart,
  previewResult,
  previewError,
  onPreview,
  onCancel,
  onSave,
  onStart,
}: OcrRegionSelectorProps) {
  const [draft, setDraft] = useState(() => mirrorOcrRegion(
    normalizeOcrRegion(initialRegion),
    videoTransform,
  ))
  const [timeSeconds, setTimeSeconds] = useState(initialTime)
  const [frameReady, setFrameReady] = useState(false)
  const stageRef = useRef<HTMLDivElement>(null)
  const videoRef = useRef<HTMLVideoElement>(null)
  const cropCanvasRef = useRef<HTMLCanvasElement>(null)
  const interactionRef = useRef<Interaction | null>(null)
  const duration = Math.max(0, video?.durationSeconds ?? 0)

  const sourceRegion = mirrorOcrRegion(draft, videoTransform)

  useEffect(() => {
    if (!open) return
    setDraft(mirrorOcrRegion(normalizeOcrRegion(initialRegion), videoTransform))
    setTimeSeconds(Math.min(Math.max(0, initialTime), duration || initialTime))
    setFrameReady(false)
    interactionRef.current = null
  }, [
    duration,
    initialRegion.x,
    initialRegion.y,
    initialRegion.width,
    initialRegion.height,
    initialTime,
    open,
    videoTransform.flipHorizontal,
    videoTransform.flipVertical,
  ])

  const drawCropPreview = useCallback(() => {
    const player = videoRef.current
    const canvas = cropCanvasRef.current
    if (!player || !canvas || player.readyState < 2 || player.videoWidth <= 0 || player.videoHeight <= 0) {
      return
    }

    const region = mirrorOcrRegion(draft, videoTransform)
    const sourceX = Math.round(region.x * player.videoWidth)
    const sourceY = Math.round(region.y * player.videoHeight)
    const sourceWidth = Math.max(1, Math.round(region.width * player.videoWidth))
    const sourceHeight = Math.max(1, Math.round(region.height * player.videoHeight))
    const maximumWidth = 640
    const scale = Math.min(1, maximumWidth / sourceWidth)
    canvas.width = Math.max(1, Math.round(sourceWidth * scale))
    canvas.height = Math.max(1, Math.round(sourceHeight * scale))
    const context = canvas.getContext('2d')
    if (!context) return
    context.clearRect(0, 0, canvas.width, canvas.height)
    context.drawImage(
      player,
      sourceX,
      sourceY,
      Math.min(sourceWidth, player.videoWidth - sourceX),
      Math.min(sourceHeight, player.videoHeight - sourceY),
      0,
      0,
      canvas.width,
      canvas.height,
    )
  }, [draft, videoTransform])

  useEffect(() => {
    if (!open || !frameReady) return
    drawCropPreview()
  }, [drawCropPreview, frameReady, open])

  useEffect(() => {
    if (!open) return
    const ownerWindow = stageRef.current?.ownerDocument.defaultView ?? window
    const handlePointerMove = (event: PointerEvent) => {
      const interaction = interactionRef.current
      const stage = stageRef.current
      if (!interaction || !stage) return
      event.preventDefault()
      const bounds = stage.getBoundingClientRect()
      const deltaX = (event.clientX - interaction.clientX) / Math.max(1, bounds.width)
      const deltaY = (event.clientY - interaction.clientY) / Math.max(1, bounds.height)
      setDraft(interaction.mode === 'move'
        ? moveOcrRegion(interaction.region, deltaX, deltaY)
        : resizeOcrRegion(interaction.region, interaction.handle!, deltaX, deltaY))
    }
    const finishInteraction = () => {
      interactionRef.current = null
    }
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !previewBusy) onCancel()
    }

    ownerWindow.addEventListener('pointermove', handlePointerMove)
    ownerWindow.addEventListener('pointerup', finishInteraction)
    ownerWindow.addEventListener('pointercancel', finishInteraction)
    ownerWindow.addEventListener('keydown', handleKeyDown)
    return () => {
      ownerWindow.removeEventListener('pointermove', handlePointerMove)
      ownerWindow.removeEventListener('pointerup', finishInteraction)
      ownerWindow.removeEventListener('pointercancel', finishInteraction)
      ownerWindow.removeEventListener('keydown', handleKeyDown)
    }
  }, [onCancel, open, previewBusy])

  if (!open || !video?.playbackUrl) return null

  const seekTo = (nextTime: number) => {
    const normalized = Math.min(duration, Math.max(0, nextTime))
    setTimeSeconds(normalized)
    setFrameReady(false)
    if (videoRef.current) videoRef.current.currentTime = normalized
  }

  const beginMove = (event: ReactPointerEvent<HTMLDivElement>) => {
    event.preventDefault()
    event.stopPropagation()
    interactionRef.current = {
      mode: 'move',
      clientX: event.clientX,
      clientY: event.clientY,
      region: draft,
    }
  }

  const beginResize = (
    event: ReactPointerEvent<HTMLSpanElement>,
    handle: OcrResizeHandle,
  ) => {
    event.preventDefault()
    event.stopPropagation()
    interactionRef.current = {
      mode: 'resize',
      handle,
      clientX: event.clientX,
      clientY: event.clientY,
      region: draft,
    }
  }

  const handleRegionKeyDown = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    if (!['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) return
    event.preventDefault()
    const step = event.shiftKey ? 0.02 : 0.005
    setDraft((current) => moveOcrRegion(
      current,
      event.key === 'ArrowLeft' ? -step : event.key === 'ArrowRight' ? step : 0,
      event.key === 'ArrowUp' ? -step : event.key === 'ArrowDown' ? step : 0,
    ))
  }

  const regionStyle = {
    left: `${draft.x * 100}%`,
    top: `${draft.y * 100}%`,
    width: `${draft.width * 100}%`,
    height: `${draft.height * 100}%`,
  } as CSSProperties
  const pixelWidth = Math.max(1, Math.round((video.width ?? 0) * sourceRegion.width))
  const pixelHeight = Math.max(1, Math.round((video.height ?? 0) * sourceRegion.height))
  const videoAspectRatio = Math.max(1, video.width ?? 16) / Math.max(1, video.height ?? 9)

  return (
    <div className="ocr-region-modal" role="presentation">
      <button
        type="button"
        className="ocr-region-modal__backdrop"
        aria-label="Đóng chọn vùng OCR"
        disabled={previewBusy}
        onClick={onCancel}
      />
      <section
        className="ocr-region-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="ocr-region-dialog-title"
      >
        <header>
          <div>
            <span>VÙNG NHẬN DẠNG PHỤ ĐỀ CỨNG</span>
            <h2 id="ocr-region-dialog-title">Chọn khung quét OCR</h2>
            <p>Kéo và đổi kích thước khung xanh để chỉ bao quanh phần chữ phụ đề.</p>
          </div>
          <button type="button" aria-label="Đóng" disabled={previewBusy} onClick={onCancel}>
            <X size={19} />
          </button>
        </header>

        <div className="ocr-region-dialog__body">
          <div className="ocr-region-editor">
            <div
              ref={stageRef}
              className="ocr-region-stage"
              style={{
                aspectRatio: `${Math.max(1, video.width ?? 16)} / ${Math.max(1, video.height ?? 9)}`,
                width: `min(100%, ${Math.round(560 * videoAspectRatio)}px)`,
              }}
            >
              <video
                ref={videoRef}
                crossOrigin="anonymous"
                src={video.playbackUrl}
                preload="auto"
                playsInline
                muted
                style={{
                  transform: `scale(${videoTransform.flipHorizontal ? -1 : 1}, ${videoTransform.flipVertical ? -1 : 1})`,
                }}
                onLoadedMetadata={(event) => {
                  const player = event.currentTarget
                  player.pause()
                  player.currentTime = Math.min(duration, Math.max(0, timeSeconds))
                }}
                onLoadedData={() => {
                  setFrameReady(true)
                  drawCropPreview()
                }}
                onSeeked={() => {
                  setFrameReady(true)
                  drawCropPreview()
                }}
              />
              <div className="ocr-region-mask ocr-region-mask--top" style={{ height: `${draft.y * 100}%` }} />
              <div className="ocr-region-mask ocr-region-mask--bottom" style={{ top: `${(draft.y + draft.height) * 100}%` }} />
              <div className="ocr-region-mask ocr-region-mask--left" style={{ top: `${draft.y * 100}%`, width: `${draft.x * 100}%`, height: `${draft.height * 100}%` }} />
              <div className="ocr-region-mask ocr-region-mask--right" style={{ top: `${draft.y * 100}%`, left: `${(draft.x + draft.width) * 100}%`, height: `${draft.height * 100}%` }} />
              <div
                className="ocr-selection-region"
                style={regionStyle}
                tabIndex={0}
                role="slider"
                aria-label="Vùng quét OCR. Kéo để di chuyển hoặc dùng phím mũi tên."
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={Math.round(draft.y * 100)}
                aria-valuetext={`X ${Math.round(sourceRegion.x * 100)}%, Y ${Math.round(sourceRegion.y * 100)}%, rộng ${Math.round(sourceRegion.width * 100)}%, cao ${Math.round(sourceRegion.height * 100)}%`}
                onPointerDown={beginMove}
                onKeyDown={handleRegionKeyDown}
              >
                <span className="ocr-selection-region__label"><ScanLine size={13} /> Vùng OCR</span>
                {resizeHandles.map((handle) => (
                  <span
                    key={handle}
                    className={`ocr-resize-handle ocr-resize-handle--${handle}`}
                    aria-hidden="true"
                    onPointerDown={(event) => beginResize(event, handle)}
                  />
                ))}
              </div>
            </div>

            <div className="ocr-frame-controls">
              <button type="button" title="Lùi 5 giây" onClick={() => seekTo(timeSeconds - 5)}>
                <ChevronLeft size={16} /> 5s
              </button>
              <input
                type="range"
                min={0}
                max={Math.max(0.1, duration)}
                step={0.1}
                value={Math.min(timeSeconds, Math.max(0.1, duration))}
                aria-label="Chọn thời điểm xem phụ đề"
                onChange={(event) => seekTo(event.currentTarget.valueAsNumber)}
              />
              <button type="button" title="Tiến 5 giây" onClick={() => seekTo(timeSeconds + 5)}>
                5s <ChevronRight size={16} />
              </button>
              <output>{formatTime(timeSeconds)} / {formatTime(duration)}</output>
            </div>

            <div className="ocr-region-help">
              <span>{Math.round(sourceRegion.x * 100)}% × {Math.round(sourceRegion.y * 100)}%</span>
              <strong>{pixelWidth} × {pixelHeight}px</strong>
              <span>Giữ khung sát chữ để OCR nhanh và chính xác hơn.</span>
            </div>
          </div>

          <aside className="ocr-test-panel">
            <div className="ocr-test-panel__heading">
              <div><span>ẢNH GỬI VÀO OCR</span><small>Frame tại {formatTime(timeSeconds)}</small></div>
              <button
                type="button"
                disabled={previewBusy || !frameReady}
                onClick={() => onPreview(timeSeconds, sourceRegion)}
              >
                {previewBusy ? <LoaderCircle className="spin" size={15} /> : <ScanLine size={15} />}
                Quét thử
              </button>
            </div>
            <div className="ocr-crop-preview">
              <canvas ref={cropCanvasRef} aria-label="Ảnh cắt vùng OCR" />
            </div>
            <div className={`ocr-test-result ${previewError ? 'is-error' : ''}`} aria-live="polite">
              {previewBusy ? (
                <p><LoaderCircle className="spin" size={16} /> Đang nhận dạng frame bằng PaddleOCR…</p>
              ) : previewError ? (
                <p>{previewError}</p>
              ) : previewResult ? (
                previewResult.lines.length > 0 ? (
                  <>
                    <strong>{previewResult.lines.map((line) => line.text).join('\n')}</strong>
                    <small>Độ tin cậy trung bình {Math.round(previewResult.averageConfidence * 100)}%</small>
                  </>
                ) : <p>Không tìm thấy chữ trong vùng này. Hãy đổi frame hoặc nới rộng khung.</p>
              ) : (
                <p>Bấm “Quét thử” để kiểm tra chữ trước khi xử lý toàn bộ video.</p>
              )}
            </div>
          </aside>
        </div>

        <footer>
          <button
            type="button"
            className="ocr-region-reset"
            disabled={previewBusy}
            onClick={() => setDraft(mirrorOcrRegion(defaultOcrRegion, videoTransform))}
          >
            <RotateCcw size={15} /> Đặt lại
          </button>
          <span className="ocr-region-start-note">
            {canStart ? '' : 'Hãy hủy, tiếp tục hoặc xử lý xong công việc hiện tại trước khi quét mới.'}
          </span>
          <button type="button" disabled={previewBusy} onClick={onCancel}>Hủy</button>
          <button type="button" disabled={previewBusy} onClick={() => onSave(sourceRegion)}>
            <Check size={15} /> Lưu vùng
          </button>
          <button
            type="button"
            className="is-primary"
            title={canStart ? 'Lưu vùng và bắt đầu OCR' : 'Hãy hoàn tất, hủy hoặc xử lý công việc hiện tại trước.'}
            disabled={previewBusy || !canStart}
            onClick={() => onStart(sourceRegion)}
          >
            <ScanLine size={15} /> Lưu và quét OCR
          </button>
        </footer>
      </section>
    </div>
  )
}
