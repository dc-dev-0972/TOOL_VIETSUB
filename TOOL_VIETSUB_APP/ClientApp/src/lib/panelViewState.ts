import { createContext, useContext, useEffect, useRef, type RefObject } from 'react'

const storageKey = 'tool-vietsub:panel-view-state:v1'

type StoredViewState = Record<string, unknown>

type PanelViewStateCaptureContextValue = {
  registerCapture: (capture: () => void) => () => void
}

export const PanelViewStateCaptureContext = createContext<PanelViewStateCaptureContextValue | null>(null)

function readStoredState(): StoredViewState {
  if (typeof window === 'undefined') return {}

  try {
    const raw = window.localStorage.getItem(storageKey)
    if (!raw) return {}
    const parsed: unknown = JSON.parse(raw)
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
      ? parsed as StoredViewState
      : {}
  } catch {
    return {}
  }
}

function writeStoredState(state: StoredViewState) {
  if (typeof window === 'undefined') return

  try {
    window.localStorage.setItem(storageKey, JSON.stringify(state))
  } catch {
    // View state is best effort. A blocked or full storage must not affect editing.
  }
}

export function readPanelViewState<T>(key: string, fallback: T): T {
  const value = readStoredState()[key]
  return value === undefined ? fallback : value as T
}

export function writePanelViewState(key: string, value: unknown) {
  const state = readStoredState()
  state[key] = value
  writeStoredState(state)
}

export function usePanelViewStateCapture(capture: () => void) {
  const context = useContext(PanelViewStateCaptureContext)
  const captureRef = useRef(capture)
  captureRef.current = capture

  useEffect(() => {
    if (!context) return
    return context.registerCapture(() => captureRef.current())
  }, [context])
}

export function createPanelViewKey(panelId: string, scope = 'workspace', area = 'root') {
  return `${panelId}:${scope}:${area}`
}

type ScrollAxis = 'top' | 'left'

function getScrollPosition(element: HTMLElement, axis: ScrollAxis) {
  return axis === 'left' ? element.scrollLeft : element.scrollTop
}

function setScrollPosition(element: HTMLElement, axis: ScrollAxis, value: number) {
  if (axis === 'left') {
    element.scrollLeft = value
  } else {
    element.scrollTop = value
  }
}

function getMaximumScroll(element: HTMLElement, axis: ScrollAxis) {
  return axis === 'left'
    ? Math.max(0, element.scrollWidth - element.clientWidth)
    : Math.max(0, element.scrollHeight - element.clientHeight)
}

export function usePersistentScrollPosition<T extends HTMLElement>(
  elementRef: RefObject<T | null>,
  key: string,
  axis: ScrollAxis = 'top',
  onRestoringChange?: (restoring: boolean) => void,
) {
  useEffect(() => {
    const element = elementRef.current
    if (!element) return

    const savedPosition = Math.max(0, Number(readPanelViewState(key, 0)) || 0)
    let restoring = true
    let firstFrame = 0
    let secondFrame = 0

    const restore = () => {
      const position = Math.min(savedPosition, getMaximumScroll(element, axis))
      setScrollPosition(element, axis, position)
    }

    const handleScroll = () => {
      if (restoring) return
      writePanelViewState(key, getScrollPosition(element, axis))
    }

    onRestoringChange?.(true)

    // Set it immediately for a fast return, then repeat after layout so a
    // virtualized list or a resized detached window can expose its full range.
    restore()
    element.addEventListener('scroll', handleScroll, { passive: true })
    firstFrame = window.requestAnimationFrame(() => {
      restore()
      secondFrame = window.requestAnimationFrame(() => {
        restore()
        restoring = false
        onRestoringChange?.(false)
      })
    })

    const saveBeforePageHide = () => {
      writePanelViewState(key, getScrollPosition(element, axis))
    }
    window.addEventListener('pagehide', saveBeforePageHide)

    return () => {
      window.cancelAnimationFrame(firstFrame)
      window.cancelAnimationFrame(secondFrame)
      onRestoringChange?.(false)
      saveBeforePageHide()
      window.removeEventListener('pagehide', saveBeforePageHide)
      element.removeEventListener('scroll', handleScroll)
    }
  }, [axis, elementRef, key, onRestoringChange])
}
