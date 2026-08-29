import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from 'react'
import { ExternalLink, Undo2 } from 'lucide-react'
import { hasNativeHost, postToHost, subscribeToHost } from '../lib/host'

export type DockablePanelId = 'settings' | 'preview' | 'subtitles' | 'timeline'

type DockablePanelProps = {
  panelId: DockablePanelId
  title: string
  defaultWidth: number
  defaultHeight: number
  onDetachedChange?: (panelId: DockablePanelId, detached: boolean) => void
  children: ReactNode
}

const panelWindowId = new URLSearchParams(window.location.search).get('detachedPanel')

export function DockablePanel({
  panelId,
  title,
  defaultWidth,
  defaultHeight,
  onDetachedChange,
  children,
}: DockablePanelProps) {
  const slotRef = useRef<HTMLDivElement>(null)
  const popupRef = useRef<Window | null>(null)
  const [detached, setDetached] = useState(false)
  const [dockTargetActive, setDockTargetActive] = useState(false)

  const dockPanel = useCallback(() => {
    if (hasNativeHost()) {
      postToHost('panel:dock', { panelId })
      return
    }

    popupRef.current?.close()
    popupRef.current = null
    setDetached(false)
    setDockTargetActive(false)
  }, [panelId])

  const detachPanel = useCallback(() => {
    if (detached) {
      if (hasNativeHost()) postToHost('panel:focus', { panelId })
      else popupRef.current?.focus()
      return
    }

    const popup = window.open(
      `/index.html?detachedPanel=${encodeURIComponent(panelId)}`,
      `tool-vietsub-panel-${panelId}`,
      `popup=yes,width=${defaultWidth},height=${defaultHeight},resizable=yes,scrollbars=no`,
    )

    if (!popup) {
      postToHost('panel:open-failed', { panelId })
      return
    }

    popupRef.current = popup
    setDetached(true)
  }, [defaultHeight, defaultWidth, detached, panelId])

  useEffect(() => subscribeToHost((message) => {
    if (message.panelId !== panelId) return

    if (message.type === 'panel:docked') {
      popupRef.current = null
      setDetached(false)
      setDockTargetActive(false)
    }

    if (message.type === 'panel:dock-preview') {
      setDockTargetActive(message.active === true)
    }
  }), [panelId])

  useEffect(() => {
    if (!panelWindowId) onDetachedChange?.(panelId, detached)
  }, [detached, onDetachedChange, panelId])

  useEffect(() => {
    if (!detached || hasNativeHost()) return

    const closedPoll = window.setInterval(() => {
      if (!popupRef.current?.closed) return
      popupRef.current = null
      setDetached(false)
      setDockTargetActive(false)
    }, 250)

    return () => window.clearInterval(closedPoll)
  }, [detached])

  useEffect(() => {
    const slot = slotRef.current
    if (!slot || !hasNativeHost() || panelWindowId) return

    let animationFrame = 0
    const reportTarget = () => {
      window.cancelAnimationFrame(animationFrame)
      animationFrame = window.requestAnimationFrame(() => {
        const rect = slot.getBoundingClientRect()
        postToHost('panel:dock-target', {
          panelId,
          x: rect.x,
          y: rect.y,
          width: rect.width,
          height: rect.height,
          viewportWidth: window.innerWidth,
          viewportHeight: window.innerHeight,
        })
      })
    }

    const observer = new ResizeObserver(reportTarget)
    observer.observe(slot)
    window.addEventListener('resize', reportTarget)
    reportTarget()

    return () => {
      window.cancelAnimationFrame(animationFrame)
      observer.disconnect()
      window.removeEventListener('resize', reportTarget)
    }
  }, [detached, panelId])

  if (panelWindowId) {
    if (panelWindowId !== panelId) {
      return <div className={`dockable-panel dockable-panel--${panelId} is-panel-window`} data-panel-id={panelId} />
    }

    return (
      <div
        className={`dockable-panel dockable-panel--${panelId} is-panel-window is-panel-window-active`}
        data-panel-id={panelId}
      >
        <button
          type="button"
          className="dockable-panel__restore"
          aria-label={`Đưa ${title} về cửa sổ chính`}
          title={`Đưa ${title} về cửa sổ chính`}
          onClick={dockPanel}
        >
          <Undo2 size={14} />
        </button>
        {children}
      </div>
    )
  }

  return (
    <div
      ref={slotRef}
      className={`dockable-panel dockable-panel--${panelId} ${detached ? 'is-detached' : ''} ${dockTargetActive ? 'is-dock-target' : ''}`}
      data-panel-id={panelId}
    >
      {detached ? (
        null
      ) : (
        <>
          <button
            type="button"
            className="dockable-panel__detach"
            aria-label={`Tách ${title} ra cửa sổ riêng`}
            title={`Tách ${title} ra cửa sổ riêng`}
            onClick={detachPanel}
          >
            <ExternalLink size={14} />
          </button>
          {children}
        </>
      )}
    </div>
  )
}
