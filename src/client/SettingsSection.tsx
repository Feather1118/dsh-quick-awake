/**
 * Settings → Quick Awake. The form follows the Host configForms namespace; all
 * changes go through configForms so the profile stays the source of truth.
 */
import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from 'react'
import type { ReactNode, CSSProperties } from 'react'
import {
  DEFAULT_AGENT_PRESET,
  DEFAULT_ENABLED,
  DEFAULT_MODEL_KEY,
  DEFAULT_REASONING_EFFORT,
  DEFAULT_SHORTCUT,
  RPC,
  RPC_CHANNEL,
  formatShortcutForDisplay,
  shortcutFromKeyEvent,
  validateShortcut,
} from '../shared.mjs'
import { dictionaries } from './locales'

interface ConfigShape { enabled?: unknown; shortcut?: unknown; agentPreset?: unknown; model?: unknown; reasoningEffort?: unknown }
interface ConfigSnapshot { value?: ConfigShape; status?: string; writable?: boolean }
interface ConfigMutationOp { op: 'set' | 'unset'; path: string[]; value?: unknown }
interface ConfigScope {
  getSnapshot(): ConfigSnapshot
  subscribe(listener: () => void): () => void
  mutate?(ops: readonly ConfigMutationOp[]): Promise<boolean>
  set?(path: string, value: unknown): Promise<boolean>
  unset?(path: string): Promise<boolean>
}
interface RpcFace {
  call(channel: string, endpoint: string, payload: unknown, signal?: AbortSignal): Promise<any>
}
interface RemoteSnapshot {
  available: boolean
  ready?: boolean
  enabled: boolean
  shortcut: string
  registered: boolean
  conflict?: string | null
  error?: string | null
  options?: HostOptions
}
interface PresetOption { id: string; name?: string }
interface EffortOption { id: string; name?: string }
interface ModelOption {
  key: string
  provider: string
  model: string
  name: string
  providerName: string
  efforts: EffortOption[]
  defaultEffort?: string
}
interface DefaultModelInfo { key: string; provider: string; model: string; reasoningEffort?: string }
interface HostOptions {
  loaded?: boolean
  presets?: PresetOption[]
  models?: ModelOption[]
  defaultModel?: DefaultModelInfo | null
}
interface SettingsProps {
  scope: ConfigScope
  connection?: { rpc?: RpcFace } | null
  t?: (key: string) => string
}
interface Draft { enabled: boolean; shortcut: string; agentPreset: string; model: string; reasoningEffort: string }
interface Notice { ok: boolean; text: string }

function draftFrom(snapshot: ConfigSnapshot | undefined): Draft {
  const value = snapshot?.value ?? {}
  const text = (input: unknown, fallback: string): string => typeof input === 'string' ? input : fallback
  return {
    enabled: typeof value.enabled === 'boolean' ? value.enabled : DEFAULT_ENABLED,
    shortcut: typeof value.shortcut === 'string' && value.shortcut.trim() !== '' ? value.shortcut : DEFAULT_SHORTCUT,
    agentPreset: text(value.agentPreset, DEFAULT_AGENT_PRESET).trim() || DEFAULT_AGENT_PRESET,
    model: text(value.model, DEFAULT_MODEL_KEY).trim(),
    reasoningEffort: text(value.reasoningEffort, DEFAULT_REASONING_EFFORT).trim(),
  }
}

function isPureModifier(event: KeyboardEvent): boolean {
  if (['Shift', 'Control', 'Alt', 'Meta', 'AltGraph', 'OS', 'CapsLock'].includes(event.key)) return true
  return /^(Shift|Control|Alt|Meta|OS)(Left|Right)$/.test(event.code)
}

export function SettingsSection({ scope, connection, t }: SettingsProps): ReactNode {
  const subscribe = useCallback((listener: () => void) => scope.subscribe(listener), [scope])
  const getSnapshot = useCallback(() => scope.getSnapshot(), [scope])
  const snapshot = useSyncExternalStore(subscribe, getSnapshot)
  const current = draftFrom(snapshot)

  const [draft, setDraft] = useState<Draft | null>(null)
  const shown = draft ?? current
  const [busy, setBusy] = useState<'save' | 'reset' | null>(null)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [recording, setRecording] = useState(false)
  const [recordingError, setRecordingError] = useState<string | null>(null)
  const [remote, setRemote] = useState<RemoteSnapshot | null>(null)
  const [remoteFetched, setRemoteFetched] = useState(false)

  const connectionRef = useRef(connection)
  connectionRef.current = connection
  const label = (key: string): string => (typeof t === 'function' ? t(key) : (dictionaries.zh?.[key] ?? key))

  const call = useCallback(async (method: string, payload: unknown): Promise<any> => {
    const rpc = connectionRef.current?.rpc
    if (!rpc || typeof rpc.call !== 'function') return null
    try {
      return await rpc.call(RPC_CHANNEL, method, payload)
    } catch {
      return null
    }
  }, [])

  const refreshRemote = useCallback(async (): Promise<RemoteSnapshot | null> => {
    const result = await call(RPC.GET_STATE, {})
    if (result?.ok && result.value) {
      setRemote(result.value)
      setRemoteFetched(true)
      return result.value
    }
    setRemote(null)
    setRemoteFetched(true)
    return null
  }, [call])

  useEffect(() => {
    let alive = true
    void call(RPC.GET_STATE, {}).then((result: any) => {
      if (!alive) return
      if (result?.ok && result.value) setRemote(result.value)
      else setRemote(null)
      setRemoteFetched(true)
    })
    return () => { alive = false }
  }, [call])

  // The Host starts the companion asynchronously on plugin activation. Poll
  // briefly until it reports ready, then stop.
  useEffect(() => {
    if (!remoteFetched || !remote || remote.ready !== false) return undefined
    const timer = window.setTimeout(() => { void refreshRemote() }, 400)
    return () => { window.clearTimeout(timer) }
  }, [remoteFetched, remote, refreshRemote])

  // Presets and the model catalog are loaded asynchronously by the Host; poll
  // briefly until the Settings selectors can offer real choices.
  useEffect(() => {
    if (!remoteFetched || !remote || remote.ready === false) return undefined
    if (remote.options?.loaded === true) return undefined
    const timer = window.setTimeout(() => { void refreshRemote() }, 500)
    return () => { window.clearTimeout(timer) }
  }, [remoteFetched, remote, refreshRemote])

  useEffect(() => {
    if (!recording) return undefined
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault()
        event.stopPropagation()
        setRecording(false)
        setRecordingError(null)
        return
      }
      if (isPureModifier(event)) return
      event.preventDefault()
      event.stopPropagation()
      const canonical = shortcutFromKeyEvent(event)
      if (canonical === null || canonical === undefined) {
        setRecordingError(label('invalidShortcut'))
        return
      }
      setDraft(previous => ({ ...(previous ?? draftFrom(scope.getSnapshot())), shortcut: canonical }))
      setRecording(false)
      setRecordingError(null)
      setNotice(null)
    }
    const onBlur = () => {
      setRecording(false)
      setRecordingError(null)
    }
    window.addEventListener('keydown', onKeyDown, true)
    window.addEventListener('blur', onBlur)
    return () => {
      window.removeEventListener('keydown', onKeyDown, true)
      window.removeEventListener('blur', onBlur)
    }
  }, [recording, scope])

  const applyOps = async (ops: readonly ConfigMutationOp[]): Promise<boolean> => {
    if (typeof scope.mutate === 'function') return await scope.mutate(ops)
    for (const operation of ops) {
      if (operation.op === 'set') {
        if (typeof scope.set !== 'function') return false
        if (!(await scope.set(operation.path[0]!, operation.value))) return false
      } else {
        if (typeof scope.unset !== 'function') return false
        if (!(await scope.unset(operation.path[0]!))) return false
      }
    }
    return true
  }

  const save = async (): Promise<void> => {
    if (busy !== null) return
    setNotice(null)
    setRecording(false)
    setRecordingError(null)
    const validated = validateShortcut(shown.shortcut)
    if (!validated.ok) {
      setNotice({ ok: false, text: label('invalidShortcut') })
      return
    }
    if (remote?.available !== true) {
      setNotice({ ok: false, text: label('unavailable') })
      return
    }
    setBusy('save')
    try {
      const applied = await call(RPC.APPLY, {
        enabled: shown.enabled,
        shortcut: validated.canonical,
        agentPreset: shown.agentPreset,
        model: shown.model,
        reasoningEffort: shown.reasoningEffort,
      })
      if (!applied?.ok) {
        const code = applied?.error?.code ?? ''
        const text = code === 'quick-awake/shortcut-conflict'
          ? label('conflict')
          : code === 'quick-awake/invalid-shortcut'
            ? label('invalidShortcut')
            : code === 'quick-awake/invalid-option'
              ? label('invalidOption')
              : code === 'quick-awake/companion-unavailable' ? label('companionUnavailable') : label('saveFailed')
        setNotice({ ok: false, text })
        return
      }
      const accepted = await applyOps([
        { op: 'set', path: ['enabled'], value: shown.enabled },
        { op: 'set', path: ['shortcut'], value: validated.canonical },
        { op: 'set', path: ['agentPreset'], value: shown.agentPreset },
        { op: 'set', path: ['model'], value: shown.model },
        { op: 'set', path: ['reasoningEffort'], value: shown.reasoningEffort },
      ])
      if (!accepted) throw new Error('config write rejected')
      setDraft(null)
      setNotice({ ok: true, text: label('saved') })
    } catch {
      await call(RPC.SYNC, {})
      setNotice({ ok: false, text: label('saveFailed') })
    } finally {
      setBusy(null)
      await refreshRemote()
    }
  }

  const resetDefaults = async (): Promise<void> => {
    if (busy !== null || remote?.available !== true) return
    setNotice(null)
    setRecording(false)
    setRecordingError(null)
    setBusy('reset')
    try {
      const applied = await call(RPC.APPLY, {
        enabled: DEFAULT_ENABLED,
        shortcut: DEFAULT_SHORTCUT,
        agentPreset: DEFAULT_AGENT_PRESET,
        model: DEFAULT_MODEL_KEY,
        reasoningEffort: DEFAULT_REASONING_EFFORT,
      })
      if (!applied?.ok) {
        setNotice({
          ok: false,
          text: applied?.error?.code === 'quick-awake/shortcut-conflict' ? label('conflict') : label('resetFailed'),
        })
        return
      }
      const accepted = await applyOps([
        { op: 'unset', path: ['enabled'] },
        { op: 'unset', path: ['shortcut'] },
        { op: 'unset', path: ['agentPreset'] },
        { op: 'unset', path: ['model'] },
        { op: 'unset', path: ['reasoningEffort'] },
      ])
      if (!accepted) throw new Error('config clear rejected')
      setDraft(null)
      setNotice({ ok: true, text: label('resetDone') })
    } catch {
      await call(RPC.SYNC, {})
      setNotice({ ok: false, text: label('resetFailed') })
    } finally {
      setBusy(null)
      await refreshRemote()
    }
  }

  const loading = snapshot?.status === 'loading'
  const writable = snapshot?.writable !== false && !loading
  const available = remote?.available === true
  const companionReady = remote?.ready !== false
  const optionsLoaded = remote?.options?.loaded === true
  const disabled = !writable || busy !== null || !available || !companionReady || !optionsLoaded

  let statusText = label('statusLoading')
  let statusTone: 'brand' | 'idle' | 'warn' = 'idle'
  if (remoteFetched) {
    if (!available) {
      statusText = label('statusUnavailable')
      statusTone = 'warn'
    } else if (remote?.ready === false) {
      statusText = label('statusLoading')
      statusTone = 'idle'
    } else if (!remote?.enabled) {
      statusText = label('statusOff')
      statusTone = 'idle'
    } else if (!remote.registered) {
      statusText = label('statusNotRegistered')
      statusTone = 'warn'
    } else {
      statusText = `${label('statusOn')}${formatShortcutForDisplay(remote.shortcut)}`
      statusTone = 'brand'
    }
  }
  const dotColor = statusTone === 'warn'
    ? 'var(--dsw-alias-state-warn-primary)'
    : statusTone === 'brand'
      ? 'var(--dsw-alias-brand-primary)'
      : 'var(--dsw-alias-state-idle-primary)'

  const hostModels = remote?.options?.models ?? []
  const defaultModelKey = remote?.options?.defaultModel?.key ?? ''
  const defaultModelName = hostModels.find(item => item.key === defaultModelKey)?.name ?? ''
  const effectiveModelKey = shown.model !== '' ? shown.model : defaultModelKey
  const effectiveModel = hostModels.find(item => item.key === effectiveModelKey) ?? null
  const effortChoices: EffortOption[] = [...(effectiveModel?.efforts ?? [])]
  if (shown.reasoningEffort !== '' && !effortChoices.some(item => item.id === shown.reasoningEffort)) {
    effortChoices.push({ id: shown.reasoningEffort, name: shown.reasoningEffort })
  }
  const presetKeyFor = (id: string): string | undefined => ({
    standard: 'presetStandard', chat: 'presetChat', ptc: 'presetPtc', minimal: 'presetMinimal', cordis: 'presetCordis',
  } as Record<string, string>)[id]
  const presetName = (preset: PresetOption): string => {
    const key = presetKeyFor(preset.id)
    return key ? label(key) : (preset.name || preset.id)
  }
  const presetChoices: PresetOption[] = (remote?.options?.presets && remote.options.presets.length > 0)
    ? remote.options.presets.slice()
    : ['standard', 'chat', 'ptc', 'minimal', 'cordis'].map(id => ({ id }))
  if (!presetChoices.some(item => item.id === shown.agentPreset)) presetChoices.unshift({ id: shown.agentPreset })
  const modelChoices: ModelOption[] = hostModels.slice()
  if (shown.model !== '' && !modelChoices.some(item => item.key === shown.model)) {
    modelChoices.unshift({
      key: shown.model,
      provider: shown.model.split('::')[0] ?? '',
      model: shown.model.split('::')[1] ?? shown.model,
      name: shown.model,
      providerName: '',
      efforts: [],
    })
  }
  return (
    <div style={styles.root}>
      <p style={styles.intro}>{label('intro')}</p>

      {remoteFetched && !available ? (
        <div style={styles.callout} role="status">{label('unavailable')}</div>
      ) : null}

      <div style={styles.row}>
        <div style={styles.rowText}>
          <span style={styles.label}>{label('enableLabel')}</span>
          <span style={styles.hint}>{label('enableHint')}</span>
        </div>
        <button
          type="button"
          role="switch"
          aria-checked={shown.enabled}
          aria-label={label('enableLabel')}
          disabled={disabled}
          onClick={() => {
            setDraft(previous => ({ ...(previous ?? current), enabled: !shown.enabled }))
            setNotice(null)
          }}
          style={{ ...styles.switch, ...(shown.enabled ? styles.switchOn : null), opacity: disabled ? 0.5 : 1 }}
        >
          <span style={{ ...styles.knob, ...(shown.enabled ? styles.knobOn : null) }} />
        </button>
      </div>

      <div style={styles.row}>
        <div style={styles.rowText}>
          <span style={styles.label}>{label('shortcutLabel')}</span>
          <span style={styles.hint}>{label('shortcutHint')}</span>
        </div>
        <div style={styles.recorderColumn}>
          <button
            type="button"
            disabled={disabled}
            onClick={() => {
              setRecording(previous => !previous)
              setRecordingError(null)
            }}
            style={{
              ...styles.recorder,
              ...(recording ? styles.recorderActive : null),
              opacity: disabled ? 0.5 : 1,
            }}
          >
            {recording ? label('recording') : (formatShortcutForDisplay(shown.shortcut) || '—')}
          </button>
          {recording ? <span style={styles.recorderHint}>{label('recordingHint')}</span> : null}
          {recordingError ? <span style={styles.recorderError}>{recordingError}</span> : null}
        </div>
      </div>

      <div style={styles.statusRow} role="status">
        <span style={{ ...styles.statusDot, background: dotColor }} />
        <span style={styles.statusText}>{statusText}</span>
      </div>

      <div style={styles.groupHead}>
        <span style={styles.label}>{label('sessionDefaultsTitle')}</span>
        <span style={styles.hint}>{label('sessionDefaultsHint')}</span>
      </div>

      <div style={styles.row}>
        <div style={styles.rowText}>
          <span style={styles.label}>{label('presetLabel')}</span>
          <span style={styles.hint}>{label('presetHint')}</span>
        </div>
        <select
          aria-label={label('presetLabel')}
          disabled={disabled}
          value={shown.agentPreset}
          onChange={(event) => {
            const agentPreset = event.target.value
            setDraft(previous => ({ ...(previous ?? current), agentPreset }))
            setNotice(null)
          }}
          style={{ ...styles.select, opacity: disabled ? 0.5 : 1 }}
        >
          {presetChoices.map(item => <option key={item.id} value={item.id}>{presetName(item)}</option>)}
        </select>
      </div>

      <div style={styles.row}>
        <div style={styles.rowText}>
          <span style={styles.label}>{label('modelLabel')}</span>
          <span style={styles.hint}>{label('modelHint')}</span>
        </div>
        <select
          aria-label={label('modelLabel')}
          disabled={disabled}
          value={shown.model}
          onChange={(event) => {
            const model = event.target.value
            setDraft(previous => {
              const base = previous ?? current
              const modelKey = model !== '' ? model : defaultModelKey
              const meta = hostModels.find(item => item.key === modelKey)
              const supported = meta?.efforts ?? []
              const keep = supported.some(item => item.id === base.reasoningEffort)
              return { ...base, model, reasoningEffort: keep ? base.reasoningEffort : '' }
            })
            setNotice(null)
          }}
          style={{ ...styles.select, opacity: disabled ? 0.5 : 1 }}
        >
          <option value="">{label('modelDefaultOption')}{defaultModelName !== '' ? ` · ${defaultModelName}` : ''}</option>
          {modelChoices.map(item => (
            <option key={item.key} value={item.key}>
              {item.providerName !== '' ? `${item.providerName} · ${item.name}` : item.name}
            </option>
          ))}
        </select>
      </div>

      <div style={styles.row}>
        <div style={styles.rowText}>
          <span style={styles.label}>{label('effortLabel')}</span>
          <span style={styles.hint}>{label('effortHint')}</span>
        </div>
        <select
          aria-label={label('effortLabel')}
          disabled={disabled}
          value={shown.reasoningEffort}
          onChange={(event) => {
            const reasoningEffort = event.target.value
            setDraft(previous => ({ ...(previous ?? current), reasoningEffort }))
            setNotice(null)
          }}
          style={{ ...styles.select, opacity: disabled ? 0.5 : 1 }}
        >
          <option value="">{label('effortDefaultOption')}</option>
          {effortChoices.map(item => <option key={item.id} value={item.id}>{item.name || item.id}</option>)}
        </select>
      </div>

      {notice ? (
        <p style={{ ...styles.notice, ...(notice.ok ? styles.noticeOk : styles.noticeError) }} role="status">
          {notice.text}
        </p>
      ) : null}
      {loading ? <p style={styles.hint}>{label('loading')}</p> : null}
      {!writable && !loading ? <p style={styles.hint}>{label('readOnly')}</p> : null}

      <div style={styles.actions}>
        <button
          type="button"
          disabled={disabled}
          onClick={() => { void save() }}
          style={{ ...styles.button, ...styles.primaryButton, opacity: disabled ? 0.5 : 1 }}
        >
          {busy === 'save' ? label('saving') : label('save')}
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={() => { void resetDefaults() }}
          style={{ ...styles.button, opacity: disabled ? 0.5 : 1 }}
        >
          {busy === 'reset' ? label('resetting') : label('reset')}
        </button>
      </div>

      <p style={styles.footerNote}>{label('footerNote')}</p>
    </div>
  )
}

const styles: Record<string, CSSProperties> = {
  root: { display: 'flex', flexDirection: 'column', gap: '14px', paddingTop: '2px', minWidth: 0 },
  intro: { margin: 0, fontSize: '13.5px', lineHeight: 1.7, color: 'var(--dsw-alias-label-secondary)' },
  callout: {
    fontSize: '12.5px',
    lineHeight: 1.6,
    color: 'var(--dsw-alias-label-secondary)',
    background: 'var(--dsw-alias-bg-layer-2)',
    border: '1px solid var(--dsw-alias-border-l1)',
    borderRadius: '8px',
    padding: '10px 12px',
  },
  row: {
    display: 'flex',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: '24px',
    padding: '14px 0',
    borderTop: '1px solid var(--dsw-alias-border-l1)',
  },
  rowText: { display: 'flex', flexDirection: 'column', gap: '4px', minWidth: 0, flex: '1 1 auto' },
  label: { fontSize: '14px', fontWeight: 600, lineHeight: 1.4, color: 'var(--dsw-alias-label-primary)' },
  hint: { fontSize: '12.5px', lineHeight: 1.6, color: 'var(--dsw-alias-label-secondary)' },
  groupHead: { display: 'flex', flexDirection: 'column', gap: '4px', paddingTop: '6px' },
  select: {
    minWidth: '200px',
    maxWidth: '56%',
    flex: '0 0 auto',
    height: '32px',
    padding: '0 10px',
    borderRadius: '8px',
    border: '1px solid var(--dsw-alias-border-l2)',
    background: 'var(--dsw-alias-bg-layer-2)',
    color: 'var(--dsw-alias-label-primary)',
    fontFamily: 'inherit',
    fontSize: '13px',
    cursor: 'pointer',
  },
  switch: {
    position: 'relative',
    flex: '0 0 auto',
    width: '38px',
    height: '22px',
    padding: 0,
    border: '1px solid var(--dsw-alias-border-l2)',
    borderRadius: '11px',
    background: 'var(--dsw-alias-bg-layer-2)',
    cursor: 'pointer',
    transition: 'background 120ms ease, border-color 120ms ease',
  },
  switchOn: { background: 'var(--dsw-alias-brand-primary)', borderColor: 'var(--dsw-alias-brand-primary)' },
  knob: {
    position: 'absolute',
    top: '2px',
    left: '2px',
    width: '16px',
    height: '16px',
    borderRadius: '50%',
    background: 'var(--dsw-alias-label-secondary)',
    transition: 'transform 120ms ease, background 120ms ease',
  },
  knobOn: { transform: 'translateX(16px)', background: 'var(--dsw-alias-bg-base)' },
  recorderColumn: { display: 'flex', flexDirection: 'column', alignItems: 'flex-end', gap: '4px', flex: '0 0 auto', maxWidth: '56%' },
  recorder: {
    minWidth: '148px',
    height: '32px',
    padding: '0 12px',
    borderRadius: '8px',
    border: '1px solid var(--dsw-alias-border-l2)',
    background: 'transparent',
    color: 'var(--dsw-alias-label-primary)',
    fontFamily: 'inherit',
    fontSize: '13px',
    fontWeight: 500,
    letterSpacing: '0.01em',
    cursor: 'pointer',
  },
  recorderActive: { borderColor: 'var(--dsw-alias-brand-primary)', color: 'var(--dsw-alias-brand-primary)' },
  recorderHint: { fontSize: '11.5px', lineHeight: 1.5, color: 'var(--dsw-alias-label-secondary)', textAlign: 'right' },
  recorderError: { fontSize: '11.5px', lineHeight: 1.5, color: 'var(--dsw-alias-state-error-primary)', textAlign: 'right' },
  statusRow: { display: 'flex', alignItems: 'flex-start', gap: '6px', minWidth: 0 },
  statusDot: { flex: '0 0 auto', width: '6px', height: '6px', borderRadius: '50%', marginTop: '6px' },
  statusText: { minWidth: 0, fontSize: '12.5px', lineHeight: 1.6, color: 'var(--dsw-alias-label-secondary)' },
  notice: { margin: 0, fontSize: '12.5px', lineHeight: 1.6 },
  noticeOk: { color: 'var(--dsw-alias-state-success-primary)' },
  noticeError: { color: 'var(--dsw-alias-state-error-primary)' },
  actions: { display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' },
  button: {
    height: '32px',
    padding: '0 14px',
    borderRadius: '8px',
    border: '1px solid var(--dsw-alias-border-l2)',
    background: 'transparent',
    color: 'var(--dsw-alias-label-primary)',
    fontFamily: 'inherit',
    fontSize: '13px',
    fontWeight: 500,
    cursor: 'pointer',
  },
  primaryButton: { borderColor: 'var(--dsw-alias-brand-primary)', color: 'var(--dsw-alias-brand-primary)' },
  footerNote: { margin: 0, fontSize: '12px', lineHeight: 1.6, color: 'var(--dsw-alias-label-secondary)' },
}
