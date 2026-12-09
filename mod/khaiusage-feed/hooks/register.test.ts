import type { On, ProcessRunInit, ProcessRunResult, SessionRateLimit, SessionUsage } from 'claude-code'
import { describe, expect, mock, test } from 'claude-code/testing'
import { buildPayload, collectorPath } from './feed'

// ---------------------------------------------------------------------------
// Fixtures
// ---------------------------------------------------------------------------

const LIMITS_A: SessionRateLimit[] = [
  { kind: 'five_hour', percentUsed: 60, resetsAt: '2026-12-09T09:20:00.000Z' },
  { kind: 'seven_day', percentUsed: 31, resetsAt: '2026-12-15T15:00:00.000Z' },
  { kind: 'spend_limit', percentUsed: 5 },
]

const PAYLOAD_A =
  '{"rate_limits":{"five_hour":{"used_percentage":60,"resets_at":1796808000},' +
  '"seven_day":{"used_percentage":31,"resets_at":1797346800}}}'

const LIMITS_B: SessionRateLimit[] = [
  { kind: 'five_hour', percentUsed: 61, resetsAt: '2026-12-09T09:20:00.000Z' },
  { kind: 'seven_day', percentUsed: 31, resetsAt: '2026-12-15T15:00:00.000Z' },
]

const PAYLOAD_B =
  '{"rate_limits":{"five_hour":{"used_percentage":61,"resets_at":1796808000},' +
  '"seven_day":{"used_percentage":31,"resets_at":1797346800}}}'

const RUN_OK: ProcessRunResult = { exitCode: 0, stdout: '', stderr: '', isStdoutTruncated: false, isStderrTruncated: false }

const START = { cwd: 'C:\\work', surface: 'desktop', isInteractive: true } as const
const TURN = { answer: 'done', durationMs: 10, isAborted: false, turnId: 't1', reason: 'answer' } as const

function usageOf(rateLimits: SessionRateLimit[]): SessionUsage {
  return { startedAt: 0, context: { window: 200_000 }, rateLimits }
}

function measureOf(rateLimits: SessionRateLimit[], changed: ('context' | 'rateLimits' | 'cost' | 'promptCache')[]) {
  return { context: { window: 200_000 }, rateLimits, changed }
}

type Run = { argv: readonly string[]; init?: ProcessRunInit }

/** What the fake engine answers a `$.process.run` with: a result, or a refusal that rejects the call. */
type RunAnswer = { value: ProcessRunResult } | { deny: string }

type WorldOptions = {
  /** How the fake engine answers `$.process.run`; resolves RUN_OK when absent. */
  run?: (e: Run) => Promise<RunAnswer> | RunAnswer
}

/**
 * The engine beneath the mod: a mocked clock, `$.session.usage` answering the
 * current limits, `$.process.run` recorded, `$.ui.log` recorded, and the
 * three events answered as core does.
 */
function world(on: On, options: WorldOptions = {}) {
  const clock = mock.clock(on, { now: 1_000_000 })
  const runs: Run[] = []
  const logs: { text: string; to: string }[] = []
  const state = { limits: LIMITS_A, usageCalls: 0, active: 0, maxActive: 0 }

  on('session.usage', () => {
    state.usageCalls++
    return { value: usageOf(state.limits) }
  })
  on('process.run', async (_, e) => {
    runs.push({ argv: e.argv, init: e.init })
    state.active++
    state.maxActive = Math.max(state.maxActive, state.active)
    try {
      return options.run ? await options.run(e) : { value: RUN_OK }
    } finally {
      state.active--
    }
  })
  on('ui.log', (_, e) => {
    logs.push({ text: e.text, to: e.to })
    return { value: undefined }
  })
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  on('session.measure', (_, e) => ({ changed: e.changed }))
  on('turn.complete', (_, e) => ({ text: e.answer }))

  return { clock, runs, logs, state }
}

// ---------------------------------------------------------------------------
// Pure helpers
// ---------------------------------------------------------------------------

describe('buildPayload', () => {
  test('keeps only five_hour and seven_day, as statusLine JSON with epoch seconds', () => {
    expect(buildPayload(LIMITS_A)).toBe(PAYLOAD_A)
  })

  test('no windows -> null', () => {
    expect(buildPayload([])).toBeNull()
  })

  test('only unusable entries -> null', () => {
    expect(
      buildPayload([
        { kind: 'five_hour', percentUsed: Number.NaN, resetsAt: '2026-12-09T09:20:00.000Z' },
        { kind: 'seven_day', percentUsed: 31, resetsAt: 'not a date' },
        { kind: 'five_hour', percentUsed: 12 },
        { kind: 'seven_day', percentUsed: Number.POSITIVE_INFINITY, resetsAt: '2026-12-15T15:00:00.000Z' },
        { kind: 'spend_limit', percentUsed: 5, resetsAt: '2026-12-15T15:00:00.000Z' },
      ]),
    ).toBeNull()
  })

  test('one usable window is sent alone', () => {
    expect(
      buildPayload([
        { kind: 'five_hour', percentUsed: Number.NaN, resetsAt: '2026-12-09T09:20:00.000Z' },
        { kind: 'seven_day', percentUsed: 31, resetsAt: '2026-12-15T15:00:00.000Z' },
      ]),
    ).toBe('{"rate_limits":{"seven_day":{"used_percentage":31,"resets_at":1797346800}}}')
  })

  test('decimal percent is kept and sub-second reset times are floored', () => {
    expect(buildPayload([{ kind: 'five_hour', percentUsed: 23.5, resetsAt: '2026-12-09T09:20:00.999Z' }])).toBe(
      '{"rate_limits":{"five_hour":{"used_percentage":23.5,"resets_at":1796808000}}}',
    )
  })
})

describe('collectorPath', () => {
  test('two folders above the plugin root', () => {
    expect(collectorPath('C:\\X\\mod\\khaiusage-feed')).toBe('C:\\X\\KhaiUSAGE.Collector.exe')
  })

  test('trailing separator and forward slashes are normalized', () => {
    expect(collectorPath('C:\\X\\mod\\khaiusage-feed\\')).toBe('C:\\X\\KhaiUSAGE.Collector.exe')
    expect(collectorPath('C:/X/mod/khaiusage-feed')).toBe('C:\\X\\KhaiUSAGE.Collector.exe')
    expect(collectorPath('C:\\X\\.\\mod\\khaiusage-feed')).toBe('C:\\X\\KhaiUSAGE.Collector.exe')
  })

  test('a UNC root keeps its server and share', () => {
    expect(collectorPath('\\\\srv\\share\\app\\mod\\khaiusage-feed')).toBe('\\\\srv\\share\\app\\KhaiUSAGE.Collector.exe')
  })
})

// ---------------------------------------------------------------------------
// Hooks
// ---------------------------------------------------------------------------

describe('hooks', () => {
  test('sessionStart_sendsOnce', async ($, on) => {
    const w = world(on)

    const result = await $.session.start(START)
    await w.clock.settle()

    expect(result).toEqual({ cwd: START.cwd })
    expect(w.state.usageCalls).toBe(1)
    expect(w.runs).toHaveLength(1)
    const run = w.runs[0]!
    expect(run.argv).toHaveLength(1)
    expect(run.argv[0]).toEndWith('\\KhaiUSAGE.Collector.exe')
    expect(run.argv[0]).not.toContain('khaiusage-feed')
    expect(run.init).toEqual({ stdin: PAYLOAD_A, timeoutMs: 5000 })
    expect(w.logs).toHaveLength(0)
  })

  test('measure_sendsOnlyWhenPayloadChanges', async ($, on) => {
    const w = world(on)
    await $.session.start(START)
    await w.clock.settle()
    expect(w.runs).toHaveLength(1)

    // Same figures as already sent: nothing.
    await $.session.measure(measureOf(LIMITS_A, ['rateLimits']))
    await w.clock.settle()
    expect(w.runs).toHaveLength(1)

    // A point moved: sent, from the event's own figures.
    await $.session.measure(measureOf(LIMITS_B, ['rateLimits']))
    await w.clock.settle()
    expect(w.runs).toHaveLength(2)
    expect(w.runs[1]!.init?.stdin).toBe(PAYLOAD_B)

    // The same again: nothing.
    await $.session.measure(measureOf(LIMITS_B, ['rateLimits', 'context']))
    await w.clock.settle()
    expect(w.runs).toHaveLength(2)
  })

  test('measure_ignoresWhenRateLimitsNotChanged', async ($, on) => {
    const w = world(on)

    const result = await $.session.measure(measureOf(LIMITS_B, ['context', 'cost']))
    await w.clock.settle()

    expect(result).toEqual({ changed: ['context', 'cost'] })
    expect(w.runs).toHaveLength(0)
  })

  test('turnComplete_throttledTo60s', async ($, on) => {
    const w = world(on)
    await $.session.start(START)
    await w.clock.settle()
    expect(w.runs).toHaveLength(1)

    // First turn end: resent even though the figures are the same.
    await w.clock.advance(1_000)
    await $.turn.complete(TURN)
    await w.clock.settle()
    expect(w.runs).toHaveLength(2)
    expect(w.runs[1]!.init?.stdin).toBe(PAYLOAD_A)

    // Within 60 s of that resend: nothing.
    await w.clock.advance(59_000)
    await $.turn.complete({ ...TURN, turnId: 't2' })
    await w.clock.settle()
    expect(w.runs).toHaveLength(2)

    // 60 s after it: resent.
    await w.clock.advance(1_000)
    await $.turn.complete({ ...TURN, turnId: 't3' })
    await w.clock.settle()
    expect(w.runs).toHaveLength(3)
    expect(w.state.usageCalls).toBeGreaterThanOrEqual(3)
  })

  test('neverRunsTwoAtOnce', async ($, on) => {
    let clock: ReturnType<typeof mock.clock> | undefined
    const w = world(on, {
      // The Collector takes 3 s (mocked clock) to exit.
      run: async () => {
        await clock!.sleep(3_000)
        return { value: RUN_OK }
      },
    })
    clock = w.clock

    // The event resolves while its Collector run is still held: never awaited.
    await $.session.start(START)
    await w.clock.settle()
    expect(w.runs).toHaveLength(1)

    await $.session.measure(measureOf(LIMITS_B, ['rateLimits']))
    await $.turn.complete(TURN)
    await w.clock.settle()
    expect(w.runs).toHaveLength(1)

    // The first run exits; the next change is sent.
    await w.clock.advance(3_000)
    await $.session.measure(measureOf(LIMITS_B, ['rateLimits']))
    await w.clock.settle()
    expect(w.runs).toHaveLength(2)
    expect(w.runs[1]!.init?.stdin).toBe(PAYLOAD_B)
    await w.clock.advance(3_000)
    expect(w.state.maxActive).toBe(1)
  })

  test('processRunRejects_doesNotThrow_and_nextResultUnchanged', async ($, on) => {
    const w = world(on, { run: () => ({ deny: 'spawn failed' }) })

    expect(await $.session.start(START)).toEqual({ cwd: START.cwd })
    await w.clock.settle()
    expect(await $.session.measure(measureOf(LIMITS_B, ['rateLimits']))).toEqual({ changed: ['rateLimits'] })
    await w.clock.settle()
    expect(await $.turn.complete(TURN)).toEqual({ text: 'done' })
    await w.clock.settle()

    // Each attempt ran (nothing left stuck in flight), none threw.
    expect(w.runs).toHaveLength(3)
  })

  test('missingCollector_logsOnceAndNeverThrows', async ($, on) => {
    const w = world(on, { run: () => ({ deny: 'ENOENT: no such file' }) })

    await $.session.start(START)
    await w.clock.settle()
    await $.session.measure(measureOf(LIMITS_B, ['rateLimits']))
    await w.clock.settle()
    await $.turn.complete(TURN)
    await w.clock.settle()

    expect(w.runs).toHaveLength(3)
    expect(w.logs).toHaveLength(1)
    const log = w.logs[0]!
    expect(log.to).toBe('debug')
    expect(log.text).toContain('KhaiUSAGE.Collector.exe')
    expect(log.text).not.toContain('rate_limits')
    expect(log.text).not.toContain('used_percentage')
  })

  test('noWindows_noRun', async ($, on) => {
    const w = world(on)
    w.state.limits = [{ kind: 'spend_limit', percentUsed: 5 }]

    await $.session.start(START)
    await w.clock.settle()
    await $.session.measure(measureOf([], ['rateLimits']))
    await w.clock.settle()
    await $.turn.complete(TURN)
    await w.clock.settle()

    expect(w.runs).toHaveLength(0)
    expect(w.logs).toHaveLength(0)
  })
})
