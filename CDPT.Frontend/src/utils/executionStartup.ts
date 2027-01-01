export type ExecutionStartupPhase = 'idle' | 'loading' | 'error';

export interface ExecutionStartupState {
  pending: boolean;
  hasRun: boolean;
  error: string;
}

/**
 * The start request can be in flight while an older, possibly accepted run is
 * still unknown to this page. Keep that state out of the run verdict: it is
 * either loading or an error, never a message that steals focus from the run.
 */
export function resolveExecutionStartupPhase({ pending, hasRun, error }: ExecutionStartupState): ExecutionStartupPhase {
  if (pending && !hasRun) return error ? 'error' : 'loading';
  return error ? 'error' : 'idle';
}
