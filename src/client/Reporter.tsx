/**
 * Headless reporter mounted inside the conversation input overlay. It has no
 * visual output: it only tells the Host which session is on screen, its title,
 * and the current DSH theme token values.
 */
import { useCallback, useEffect, useRef } from 'react'
import { TOKEN_NAMES } from '../shared.mjs'
import type { QuickAwakeTracker, ThemeTokens } from './tracker'

interface ReporterProps {
  sessionId?: string
  tracker?: QuickAwakeTracker
  useSessions?: (selector: (state: any) => any) => any
  [key: string]: unknown
}

function readTokens(probe: HTMLElement | null): ThemeTokens {
  try {
    const root = getComputedStyle(document.documentElement)
    const tokens: Record<string, string> = {}
    if (probe !== null) {
      // Resolve each custom property through a real element so the WinForms
      // companion receives plain rgb()/rgba() instead of var()/oklch()/color-mix().
      // Theme variables may be scoped to an app container rather than :root, so
      // let the probe inherit them and use a sentinel fallback to detect absence.
      const computed = getComputedStyle(probe)
      for (const name of TOKEN_NAMES) {
        probe.style.color = `var(${name}, rgb(1, 2, 3))`
        const resolved = computed.color.trim()
        if (resolved !== '' && resolved !== 'rgb(1, 2, 3)') tokens[name] = resolved
      }
      probe.style.color = ''
      return Object.keys(tokens).length === 0 ? null : tokens
    }
    for (const name of TOKEN_NAMES) {
      const value = root.getPropertyValue(name).trim()
      if (value !== '') tokens[name] = value
    }
    return Object.keys(tokens).length === 0 ? null : tokens
  } catch {
    return null
  }
}

function titleFromState(state: any, sessionId: string): string {
  try {
    const projection = state?.projectionsBySession?.[sessionId]?.values?.title
    // DSH 0.3.0-rc.5 wires the `title` projection as a plain string (or null);
    // tolerate an object view as well in case a later release wraps it.
    const fromProjection = typeof projection === 'string'
      ? projection
      : projection !== null && typeof projection === 'object' && typeof projection.title === 'string'
        ? projection.title
        : ''
    if (fromProjection.trim() !== '') return fromProjection.trim().slice(0, 120)
  } catch {
    // Another DSH release may shape the session snapshot differently; the footer
    // then simply falls back to the companion's generic "当前会话" label.
  }
  return ''
}

function fallbackUseSessions(selector: (state: any) => any): any {
  return selector(undefined)
}

export function ActiveSessionReporter(props: ReporterProps): JSX.Element {
  const sessionId = typeof props.sessionId === 'string' && props.sessionId !== '' ? props.sessionId : null
  const tracker = props.tracker
  const probeRef = useRef<HTMLSpanElement | null>(null)
  const read = useCallback(() => readTokens(probeRef.current), [])
  const readTitle = typeof props.useSessions === 'function' ? props.useSessions : fallbackUseSessions
  const title = readTitle((state: any) => (sessionId === null ? '' : titleFromState(state, sessionId))) || ''
  const resolved = typeof title === 'string' ? title : ''

  useEffect(() => {
    if (tracker === undefined || sessionId === null) return undefined
    tracker.attach(sessionId, { title: resolved, tokens: read() })
    return () => { tracker.detach(sessionId) }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tracker, sessionId, read])

  useEffect(() => {
    if (tracker === undefined || sessionId === null) return
    tracker.update(sessionId, { title: resolved })
  }, [tracker, sessionId, resolved])

  useEffect(() => {
    if (tracker === undefined || sessionId === null) return undefined
    let previous = JSON.stringify(read())
    const timer = window.setInterval(() => {
      const tokens = read()
      const next = JSON.stringify(tokens)
      if (next === previous) return
      previous = next
      tracker.update(sessionId, { tokens })
    }, 1000)
    return () => { window.clearInterval(timer) }
  }, [tracker, sessionId, read])

  return <span ref={probeRef} data-quick-awake-probe="" style={{ display: 'none' }} aria-hidden="true" />
}
