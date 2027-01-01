export interface DebugStepPointerState {
  state: string;
  currentStepId: string | null;
  pausedAtStepId: string | null;
}

const ACTIVE_DEBUG_STATES = new Set(['starting', 'running', 'paused']);

/**
 * The single Step marked by the Debug arrow.
 *
 * A paused target wins because it is the Step that will run next. While the
 * plan is running, keep pointing at the current Step even between the finish
 * of one Step and the start of the next. No arrow survives a terminal run.
 */
export function resolveDebugStepPointerId(snapshot: DebugStepPointerState): string | null {
  if (!ACTIVE_DEBUG_STATES.has(snapshot.state)) return null;
  if (snapshot.state === 'paused') return snapshot.pausedAtStepId || snapshot.currentStepId || null;
  return snapshot.currentStepId || null;
}
