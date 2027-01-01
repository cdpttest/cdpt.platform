/**
 * One live Execution page owns one session. The API lease is keyed by a
 * secret owner token; a Web Lock prevents a duplicated tab from even trying
 * to claim that token while the original page is still alive. The lock is
 * intentionally never released on refresh/unload: the browser releases it
 * as the page goes away, while the API keeps the session alive for its
 * shorter reconnect grace period.
 */
interface HeldOwnership {
  sessionId: string;
  release: () => void;
}

let held: HeldOwnership | null = null;
let pending: { sessionId: string; promise: Promise<boolean> } | null = null;

/** Release a lock only when the application explicitly discards its session. */
export function releaseExecutionOwnership() {
  const previous = held;
  held = null;
  previous?.release();
}

export async function acquireExecutionOwnership(sessionId: string): Promise<boolean> {
  if (!sessionId) return false;
  if (held?.sessionId === sessionId) return true;
  while (pending) {
    const inFlight = pending;
    const acquired = await inFlight.promise;
    if (inFlight.sessionId === sessionId) return acquired;
  }

  const entry = { sessionId, promise: null as unknown as Promise<boolean> };
  entry.promise = (async () => {
    releaseExecutionOwnership();
    const locks = typeof navigator === 'undefined' ? undefined : navigator.locks;
    if (!locks?.request) return true;

    let release!: () => void;
    const hold = new Promise<void>((resolve) => { release = resolve; });
    let resolveAcquired!: (value: boolean) => void;
    const acquired = new Promise<boolean>((resolve) => { resolveAcquired = resolve; });
    let active = true;

    void locks.request(`cdpt.execution.session.${sessionId}`, { ifAvailable: true }, async (lock) => {
      if (!lock) {
        resolveAcquired(false);
        return;
      }
      held = { sessionId, release };
      active = true;
      resolveAcquired(true);
      await hold;
      if (held?.sessionId === sessionId) held = null;
      active = false;
    }).catch(() => {
      if (active) resolveAcquired(false);
    });

    return acquired;
  })();
  pending = entry;
  try {
    return await entry.promise;
  } finally {
    if (pending === entry) pending = null;
  }
}
