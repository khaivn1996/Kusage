import type { EngineInterface, Register, SessionRateLimit } from 'claude-code'
import { buildPayload, collectorPath } from './feed'

/** How long the Collector may run before it is killed. */
const RUN_TIMEOUT_MS = 5_000

/** `turn.complete` resends the same figures at most this often. */
const TURN_RESEND_MS = 60_000

/** What one session remembers between events. */
type FeedState = {
  /** The last payload the Collector took (its run resolved). */
  lastSent: string | null
  /** When `turn.complete` last started a run, in `$.clock.now()` milliseconds. */
  lastTurnSendAt: number | null
  /** A Collector run is in flight: no second one starts. */
  isRunning: boolean
  /** The one debug line for a Collector that did not run was written. */
  hasLoggedFailure: boolean
}

/**
 * Runs the Collector with `payload` on stdin, then records it as sent. A
 * rejection (no such file, timeout, refused) is swallowed and logged once per
 * session to the debug log, without the payload.
 */
async function runCollector($: EngineInterface, state: FeedState, payload: string): Promise<void> {
  let path = ''
  try {
    path = collectorPath($.plugin.root)
    await $.process.run([path], { stdin: payload, timeoutMs: RUN_TIMEOUT_MS })
    state.lastSent = payload
  } catch (error) {
    if (!state.hasLoggedFailure) {
      state.hasLoggedFailure = true
      const reason = (error instanceof Error ? error.message : String(error)).slice(0, 200)
      try {
        $.ui.log(`KhaiUSAGE Collector did not run (${path || 'path unknown'}): ${reason}`, { to: 'debug' })
      } catch {
        // Logging is best effort.
      }
    }
  } finally {
    state.isRunning = false
  }
}

/**
 * Starts a Collector run unless one is in flight, and does not wait for it.
 *
 * @returns whether a run was started
 */
function startRun($: EngineInterface, state: FeedState, payload: string): boolean {
  if (state.isRunning) return false
  state.isRunning = true
  void runCollector($, state, payload)
  return true
}

/** The payload from the session's current figures; null when there is nothing to send. */
async function currentPayload($: EngineInterface): Promise<string | null> {
  const usage = await $.session.usage()
  return buildPayload(usage.rateLimits)
}

/** `session.start`: send the figures the session starts with. */
async function feedAtStart($: EngineInterface, state: FeedState): Promise<void> {
  const payload = await currentPayload($)
  if (payload !== null) startRun($, state, payload)
}

/** `session.measure` with `rateLimits` changed: send when the payload differs from the last sent. */
function feedAtMeasure($: EngineInterface, state: FeedState, rateLimits: readonly SessionRateLimit[]): void {
  const payload = buildPayload(rateLimits)
  if (payload !== null && payload !== state.lastSent) startRun($, state, payload)
}

/** `turn.complete`: resend the current figures, at most once per 60 s. */
async function feedAtTurnEnd($: EngineInterface, state: FeedState): Promise<void> {
  const now = await $.clock.now()
  if (state.lastTurnSendAt !== null && now - state.lastTurnSendAt < TURN_RESEND_MS) return
  if (state.isRunning) return
  const payload = await currentPayload($)
  if (payload !== null && startRun($, state, payload)) state.lastTurnSendAt = now
}

/** Swallows whatever detached work rejects with: the session never sees it. */
function ignoreFailure(): void {}

/**
 * Feeds the session's five-hour and seven-day quota to the KhaiUSAGE Collector,
 * `<plugin root>\..\..\KhaiUSAGE.Collector.exe`, as statusLine-shaped JSON on
 * its stdin. Reads `$.session.usage`, runs `$.process.run`, logs to the debug
 * log alone; never calls a model or the network, never logs the payload.
 *
 * Every run starts after `next(e)` and is never awaited by the event's result:
 * a slow, failing or missing Collector cannot slow down or break the session.
 */
export const register: Register = on => {
  // Per session: each session loads its own copy of the module.
  const state: FeedState = { lastSent: null, lastTurnSendAt: null, isRunning: false, hasLoggedFailure: false }

  on('session.start', async ($, e, next) => {
    const result = await next(e)
    feedAtStart($, state).catch(ignoreFailure)
    return result
  })

  on('session.measure', async ($, e, next) => {
    const rateLimits = Array.isArray(e.changed) && e.changed.includes('rateLimits') ? e.rateLimits : null
    const result = await next(e)
    if (rateLimits !== null) {
      try {
        feedAtMeasure($, state, rateLimits)
      } catch {
        // Never let the feed break the event.
      }
    }
    return result
  })

  on('turn.complete', async ($, e, next) => {
    const result = await next(e)
    feedAtTurnEnd($, state).catch(ignoreFailure)
    return result
  })
}
