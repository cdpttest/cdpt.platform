import type { ExecutionStepResult, ResultTableSnapshot } from '@/types/execution';

/**
 * Pure result ledger for an Execution session.
 *
 * The ledger is intentionally framework-free (no Vue imports) so it can be
 * unit tested directly. It owns:
 *  - the additive v2 result tables keyed by stable `resultId`,
 *  - legacy measurement rows for producers that only emit the legacy contract,
 *  - retirement of v2 `stepRunId`s for the "last cycle only" mode.
 *
 * Invariants:
 *  - A `resultId` is applied at most once for the lifetime of a run (including
 *    after its table has been retired). Replays are idempotent.
 *  - A retired `stepRunId` can never be reactivated or have tables restored.
 *  - Retirement physically deletes that StepRun's tables (and its subtree's)
 *    so memory does not grow with old cycles.
 */

export interface RetiredRun {
  stepRunId: string;
  stepId: string;
}

export interface ResultLedgerState {
  tables: ResultTableSnapshot[];
  legacyResults: ExecutionStepResult[];
  seenResultIds: Set<string>;
  seenLegacyKeys: Set<string>;
  retiredStepRunIds: Set<string>;
  seenStepRunIds: Set<string>;
  activeStepRunIds: Set<string>;
  stepIdByRunId: Map<string, string>;
}

export interface LedgerApplyOptions {
  showLastCycleOnly: boolean;
  /**
   * Step ids forming the subtree replaced when this result introduces a new
   * StepRun. The store computes it from the TestPlan (stepAndDescendants).
   */
  subtreeStepIds?: ReadonlySet<string> | null;
}

export interface LedgerApplyOutcome {
  status: 'applied' | 'duplicate' | 'retired';
  createdRun: { stepId: string; stepRunId: string } | null;
  retiredRuns: RetiredRun[];
  /** Step ids whose previous-cycle presentation was cleared by this call. */
  prunedStepIds: string[];
}

const EMPTY_OUTCOME: Omit<LedgerApplyOutcome, 'status'> = {
  createdRun: null,
  retiredRuns: [],
  prunedStepIds: [],
};

export function createResultLedgerState(): ResultLedgerState {
  return {
    tables: [],
    legacyResults: [],
    seenResultIds: new Set<string>(),
    seenLegacyKeys: new Set<string>(),
    retiredStepRunIds: new Set<string>(),
    seenStepRunIds: new Set<string>(),
    activeStepRunIds: new Set<string>(),
    stepIdByRunId: new Map<string, string>(),
  };
}

export function resetResultLedger(state: ResultLedgerState): void {
  state.tables = [];
  state.legacyResults = [];
  state.seenResultIds.clear();
  state.seenLegacyKeys.clear();
  state.retiredStepRunIds.clear();
  state.seenStepRunIds.clear();
  state.activeStepRunIds.clear();
  state.stepIdByRunId.clear();
}

export function isStepRunRetired(state: ResultLedgerState, stepRunId: string): boolean {
  return stepRunId !== '' && state.retiredStepRunIds.has(stepRunId);
}

export function isStepRunActive(state: ResultLedgerState, stepRunId: string): boolean {
  return stepRunId !== '' && state.activeStepRunIds.has(stepRunId);
}

/** Mark a (current) StepRun as active. Snapshot-restored runs also use this. */
export function registerActiveStepRun(
  state: ResultLedgerState,
  stepId: string,
  stepRunId: string,
): void {
  if (!stepRunId) return;
  state.seenStepRunIds.add(stepRunId);
  state.activeStepRunIds.add(stepRunId);
  if (stepId) state.stepIdByRunId.set(stepRunId, stepId);
  else if (!state.stepIdByRunId.has(stepRunId)) state.stepIdByRunId.set(stepRunId, '');
}

/**
 * Permanently retire the given StepRun ids. Tables and legacy rows belonging to
 * them are deleted; the ids stay in the retired/seen sets so late replays can
 * never resurrect them.
 */
export function retireStepRunIds(
  state: ResultLedgerState,
  stepRunIds: Iterable<string>,
): RetiredRun[] {
  const ids = new Set<string>();
  for (const id of stepRunIds) if (id) ids.add(id);
  const retired: RetiredRun[] = [];
  for (const runId of ids) {
    if (state.retiredStepRunIds.has(runId)) continue;
    const stepId = state.stepIdByRunId.get(runId) ?? '';
    state.retiredStepRunIds.add(runId);
    state.seenStepRunIds.add(runId);
    state.activeStepRunIds.delete(runId);
    state.stepIdByRunId.delete(runId);
    retired.push({ stepRunId: runId, stepId });
  }
  if (ids.size > 0) {
    state.tables = state.tables.filter((table) => !ids.has(table.stepRunId));
    state.legacyResults = state.legacyResults.filter(
      (row) => !(row.stepRunId && ids.has(row.stepRunId)),
    );
  }
  return retired;
}

/**
 * Retire every active StepRun whose step is inside `stepIds` and purge result
 * tables/subtree rows attributed to those steps. Used by last-cycle pruning and
 * when a late result for an old cycle introduces a fresh StepRun.
 */
export function retireStepRunsInSteps(
  state: ResultLedgerState,
  stepIds: ReadonlySet<string>,
): RetiredRun[] {
  if (stepIds.size === 0) return [];
  const runIds = new Set<string>();
  for (const runId of state.activeStepRunIds) {
    const stepId = state.stepIdByRunId.get(runId) ?? '';
    if (stepId && stepIds.has(stepId)) runIds.add(runId);
  }
  const retired = retireStepRunIds(state, runIds);
  state.tables = state.tables.filter(
    (table) =>
      !(table.stepRunId && runIds.has(table.stepRunId)) &&
      !(table.stepId && stepIds.has(table.stepId)),
  );
  state.legacyResults = state.legacyResults.filter(
    (row) =>
      !(row.stepRunId && runIds.has(row.stepRunId)) && !(row.stepId && stepIds.has(row.stepId)),
  );
  return retired;
}

/**
 * Last-cycle prune for a single Step (and its precomputed subtree). Returns the
 * StepRun ids that were retired.
 */
export function pruneRepeatedStep(
  state: ResultLedgerState,
  stepId: string,
  showLastCycleOnly: boolean,
  subtreeStepIds?: ReadonlySet<string> | null,
): RetiredRun[] {
  if (!showLastCycleOnly || !stepId) return [];
  const ids =
    subtreeStepIds && subtreeStepIds.size > 0 ? subtreeStepIds : new Set<string>([stepId]);
  return retireStepRunsInSteps(state, ids);
}

interface RunEnsureResult {
  status: 'ok' | 'retired';
  createdRun: { stepId: string; stepRunId: string } | null;
  retiredRuns: RetiredRun[];
  prunedStepIds: string[];
}

function ensureRunForResult(
  state: ResultLedgerState,
  stepId: string,
  stepRunId: string,
  options: LedgerApplyOptions,
): RunEnsureResult {
  const empty: RunEnsureResult = {
    status: 'ok',
    createdRun: null,
    retiredRuns: [],
    prunedStepIds: [],
  };
  if (!stepRunId) return empty;
  if (state.retiredStepRunIds.has(stepRunId)) return { ...empty, status: 'retired' };
  if (state.activeStepRunIds.has(stepRunId)) {
    if (stepId && !state.stepIdByRunId.get(stepRunId)) state.stepIdByRunId.set(stepRunId, stepId);
    return empty;
  }
  // Seen before but no longer active: this was pruned earlier, so it is a
  // replay of an old cycle and must not be re-registered.
  if (state.seenStepRunIds.has(stepRunId)) return { ...empty, status: 'retired' };
  if (!stepId) return empty;

  let retiredRuns: RetiredRun[] = [];
  let prunedStepIds: string[] = [];
  if (options.showLastCycleOnly) {
    const subtree =
      options.subtreeStepIds && options.subtreeStepIds.size > 0
        ? options.subtreeStepIds
        : new Set<string>([stepId]);
    retiredRuns = retireStepRunsInSteps(state, subtree);
    prunedStepIds = [...subtree];
  }
  registerActiveStepRun(state, stepId, stepRunId);
  return { status: 'ok', createdRun: { stepId, stepRunId }, retiredRuns, prunedStepIds };
}

/**
 * Apply one normalized v2 result table. Dedup is strictly by `resultId`.
 */
export function applyResultSnapshot(
  state: ResultLedgerState,
  table: ResultTableSnapshot,
  options: LedgerApplyOptions,
): LedgerApplyOutcome {
  if (table.stepRunId && state.retiredStepRunIds.has(table.stepRunId)) {
    return { status: 'retired', ...EMPTY_OUTCOME };
  }
  if (state.seenResultIds.has(table.resultId)) {
    return { status: 'duplicate', ...EMPTY_OUTCOME };
  }
  const ensured = ensureRunForResult(state, table.stepId ?? '', table.stepRunId, options);
  if (ensured.status === 'retired') return { status: 'retired', ...EMPTY_OUTCOME };

  state.seenResultIds.add(table.resultId);
  state.tables.push(table);
  return {
    status: 'applied',
    createdRun: ensured.createdRun,
    retiredRuns: ensured.retiredRuns,
    prunedStepIds: ensured.prunedStepIds,
  };
}

/**
 * Apply one legacy measurement row (keyed by the legacy composite key). Legacy
 * rows are only built when the payload had no v2 snapshot.
 */
export function applyLegacyResult(
  state: ResultLedgerState,
  row: ExecutionStepResult,
  options: LedgerApplyOptions,
): LedgerApplyOutcome {
  const stepRunId = row.stepRunId ?? '';
  if (stepRunId && state.retiredStepRunIds.has(stepRunId)) {
    return { status: 'retired', ...EMPTY_OUTCOME };
  }
  if (state.seenLegacyKeys.has(row.key)) {
    return { status: 'duplicate', ...EMPTY_OUTCOME };
  }
  const ensured = ensureRunForResult(state, row.stepId ?? '', stepRunId, options);
  if (ensured.status === 'retired') return { status: 'retired', ...EMPTY_OUTCOME };

  state.seenLegacyKeys.add(row.key);
  state.legacyResults.push(row);
  return {
    status: 'applied',
    createdRun: ensured.createdRun,
    retiredRuns: ensured.retiredRuns,
    prunedStepIds: ensured.prunedStepIds,
  };
}

/** Semantic measurements currently retained, in arrival order. */
export function retainedSemanticMeasurements(state: ResultLedgerState) {
  const rows: { table: ResultTableSnapshot; index: number }[] = [];
  for (const table of state.tables) {
    (table.semanticMeasurements ?? []).forEach((_measurement, index) => {
      rows.push({ table, index });
    });
  }
  return rows;
}
