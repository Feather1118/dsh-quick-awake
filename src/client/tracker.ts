/** Browser-side tracker: reports the conversation currently on screen to the Host. */
import { RPC, RPC_CHANNEL } from '../shared.mjs'

export type ThemeTokens = Record<string, string> | null

export interface TrackedSession {
  readonly seq: number
  readonly title: string
  readonly cwd: string
  readonly tokens: ThemeTokens
}

export interface SessionAttachment {
  title?: string
  cwd?: string
  tokens?: ThemeTokens
}

interface ConnectionFace {
  rpc: {
    call(channel: string, endpoint: string, payload: unknown, signal?: AbortSignal): Promise<unknown>
  }
}

/**
 * A session-scoped overlay can be mounted while another one is still
 * finishing its unmount. Entries are therefore reference-counted by session
 * identity and the most recently attached one is reported; when it detaches,
 * the next most recent still-mounted session becomes the active target.
 */
export class QuickAwakeTracker {
  private readonly entries = new Map<string, TrackedSession>()
  private sequence = 0
  private lastPayload = ''
  private disposed = false
  private readonly heartbeat: ReturnType<typeof setInterval>

  constructor(private readonly connection: ConnectionFace, private readonly open: (id: string) => void) {
    // The Host may be reloaded (plugin re-enabled, companion crash recovery)
    // without this page reloading; a periodic resend restores the target a few
    // seconds later instead of waiting for the next session switch.
    this.heartbeat = setInterval(() => { this.resend() }, 3000)
    const timer = this.heartbeat as unknown as { unref?: () => void }
    if (typeof timer.unref === 'function') timer.unref()
  }

  attach(sessionId: string, initial: SessionAttachment = {}): void {
    if (this.disposed) return
    const existing = this.entries.get(sessionId)
    this.entries.set(sessionId, {
      seq: existing?.seq ?? ++this.sequence,
      title: initial.title ?? existing?.title ?? '',
      cwd: initial.cwd ?? existing?.cwd ?? '',
      tokens: initial.tokens ?? existing?.tokens ?? null,
    })
    this.flush()
  }

  update(sessionId: string, patch: SessionAttachment): void {
    if (this.disposed) return
    const existing = this.entries.get(sessionId)
    if (existing === undefined) return
    this.entries.set(sessionId, {
      seq: existing.seq,
      title: patch.title ?? existing.title,
      cwd: patch.cwd ?? existing.cwd,
      tokens: patch.tokens !== undefined ? patch.tokens : existing.tokens,
    })
    this.flush()
  }

  detach(sessionId: string): void {
    if (this.disposed) return
    if (this.entries.delete(sessionId)) this.flush()
  }

  dispose(): void {
    if (this.disposed) return
    clearInterval(this.heartbeat)
    this.entries.clear()
    this.report({ sessionId: null })
    this.lastPayload = ''
    this.disposed = true
  }

  private flush(): void {
    let bestId = ''
    let best: TrackedSession | null = null
    for (const [sessionId, entry] of this.entries) {
      if (best === null || entry.seq > best.seq) { best = entry; bestId = sessionId }
    }
    const payload = best === null
      ? { sessionId: null }
      : { sessionId: bestId, title: best.title, cwd: best.cwd, tokens: best.tokens }
    const key = JSON.stringify(payload)
    if (key === this.lastPayload) return
    this.lastPayload = key
    this.report(payload)
  }

  private report(payload: unknown): void {
    try {
      const promise = this.connection.rpc.call(RPC_CHANNEL, RPC.REPORT_ACTIVE, payload)
      if (promise !== null && typeof promise === 'object' && 'catch' in promise) {
        ;(promise as Promise<any>).then(result => {
          const id = result?.value?.openSession
          if (!this.disposed && typeof id === 'string' && id) this.open(id)
        }).catch(() => { /* the Host is unreachable; the next change retries */ })
      }
    } catch {
      // A missing RPC bridge only means the Host is not loaded in this page.
    }
  }

  private resend(): void {
    if (this.disposed) return
    if (this.entries.size === 0) { this.report({ sessionId: null }); return }
    let bestId = ''
    let best: TrackedSession | null = null
    for (const [sessionId, entry] of this.entries) {
      if (best === null || entry.seq > best.seq) { best = entry; bestId = sessionId }
    }
    if (best === null) return
    this.report({ sessionId: bestId, title: best.title, cwd: best.cwd, tokens: best.tokens })
  }
}
