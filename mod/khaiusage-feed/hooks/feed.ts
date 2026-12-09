// Pure helpers of the khaiusage-feed mod: no `$`, no I/O, so they test alone.

/** One rate-limit window as `$.session.usage().rateLimits` reports it. */
export type RateLimitLike = {
  readonly kind: string
  readonly percentUsed: number
  readonly resetsAt?: string
}

/** The windows the Collector understands, in the order they are written. */
const KINDS = ['five_hour', 'seven_day'] as const

/** The Collector's executable, beside the `mod` folder the marketplace lives in. */
const COLLECTOR_EXE = 'KhaiUSAGE.Collector.exe'

type Window = { used_percentage: number; resets_at: number }

/** Epoch seconds of an ISO 8601 timestamp, or null when it does not parse. */
function epochSeconds(resetsAt: unknown): number | null {
  if (typeof resetsAt !== 'string' || resetsAt.length === 0) return null
  const ms = Date.parse(resetsAt)
  return Number.isFinite(ms) ? Math.floor(ms / 1000) : null
}

function usableWindow(limit: RateLimitLike | null | undefined): Window | null {
  if (limit === null || typeof limit !== 'object') return null
  const used = limit.percentUsed
  if (typeof used !== 'number' || !Number.isFinite(used)) return null
  const resetsAt = epochSeconds(limit.resetsAt)
  return resetsAt === null ? null : { used_percentage: used, resets_at: resetsAt }
}

/**
 * The statusLine-shaped JSON the Collector reads on stdin, holding only the
 * `five_hour` and `seven_day` windows whose percent is a finite number and
 * whose reset time parses (`spend_limit` and everything else is dropped).
 *
 * @returns the JSON text, or null when no window is usable (send nothing)
 */
export function buildPayload(rateLimits: readonly RateLimitLike[]): string | null {
  if (!Array.isArray(rateLimits)) return null
  const windows: Partial<Record<(typeof KINDS)[number], Window>> = {}
  let count = 0
  for (const kind of KINDS) {
    for (const limit of rateLimits) {
      if (limit?.kind !== kind) continue
      const window = usableWindow(limit)
      if (window === null) continue
      windows[kind] = window
      count++
      break
    }
  }
  return count === 0 ? null : JSON.stringify({ rate_limits: windows })
}

/**
 * `<pluginRoot>\..\..\KhaiUSAGE.Collector.exe`, normalized to a Windows path:
 * the plugin is read in place from `<AppDir>\mod\khaiusage-feed`, so the
 * Collector is the one beside the `mod` folder.
 */
export function collectorPath(pluginRoot: string): string {
  const isUnc = /^[\\/]{2}[^\\/]/.test(pluginRoot)
  const parts = pluginRoot.split(/[\\/]+/).filter(part => part.length > 0)
  // A drive (`C:`) or a UNC server and share is the root: `..` never climbs past it.
  const rootLength = isUnc ? Math.min(2, parts.length) : /^[A-Za-z]:$/.test(parts[0] ?? '') ? 1 : 0
  const stack = parts.slice(0, rootLength)
  for (const part of [...parts.slice(rootLength), '..', '..', COLLECTOR_EXE]) {
    if (part === '.') continue
    if (part === '..') {
      if (stack.length > rootLength) stack.pop()
      continue
    }
    stack.push(part)
  }
  return (isUnc ? '\\\\' : '') + stack.join('\\')
}
