// A prompt can sit in the inbox while unrelated turns finish. Never infer
// ownership from text, the most recent message or the session being idle.
import { extractAssistantReply } from './shared.mjs'

export function observeTurn(job, event) {
  const data = event?.data
  if (!data || job.closed) return
  const turn = Number.isSafeInteger(data.turn) ? data.turn : null
  if (event.type === 'turn/start') job.current = turn
  if (event.type === 'user/message' && data.source?.kind === 'user') {
    const id = data.source.rpcId
    if (id === job.id) job.turn = turn ?? job.current
    else if (job.turn != null && (turn ?? job.current) === job.turn) job.mixed = true
    else job.other = turn ?? job.current
    if (job.turn != null && job.other === job.turn) job.mixed = true
  }
  if (job.turn != null && turn === job.turn) {
    if (event.type === 'assistant/message') {
      const text = extractAssistantReply([event], 64000)
      if (text) job.text = text
    }
    if (event.type === 'turn/end') {
      job.closed = true
      job.reason = data.reason?.kind ?? data.reason
    }
  }
  if (event.type === 'turn/end') job.current = null
}

export function resultFor(job, records) {
  if (job.mixed || job.turn == null) return null
  if (job.reason && job.reason !== 'completed') {
    return { status: 'error', text: '本轮未正常完成，请在 DSH 查看。' }
  }
  const matching = Array.isArray(records) ? records.filter(row => (row.event ?? row).data?.turn === job.turn) : []
  const text = extractAssistantReply(matching, 64000) || job.text
  return text ? { status: 'done', text } : null
}
