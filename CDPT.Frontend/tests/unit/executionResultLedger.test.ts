import test from 'node:test';
import assert from 'node:assert/strict';
import {
  applyLegacyResult,
  applyResultSnapshot,
  createResultLedgerState,
  isStepRunActive,
  isStepRunRetired,
  pruneRepeatedStep,
  registerActiveStepRun,
  resetResultLedger,
  retireStepRunIds,
  retireStepRunsInSteps
} from '../../src/utils/executionResultLedger.ts';
import type {
  ExecutionStepResult,
  ResultTableSnapshot
} from '../../src/types/execution.ts';

function table(
  resultId: string,
  overrides: Partial<ResultTableSnapshot> = {}
): ResultTableSnapshot {
  return {
    schemaVersion: '2.0',
    resultId,
    stepRunId: 'run-1',
    stepId: 'step-1',
    stepName: 'Voltage Check',
    tableName: 'Measurements',
    timestamp: '2026-12-30T10:00:00Z',
    sourceColumns: [],
    sourceRows: [],
    semanticMeasurements: [
      {
        name: 'Voltage',
        value: { kind: 'Number', number: 5.01 },
        unit: 'V',
        verdict: 'Pass',
        sourceRowIndex: 0
      }
    ],
    display: {
      renderer: 'Measurement',
      columns: [
        { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
        { key: 'value', title: 'Value', valueKind: 'Number', role: 'Value' },
        { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' }
      ],
      rows: [
        {
          name: { kind: 'Text', text: 'Voltage' },
          value: { kind: 'Number', number: 5.01 },
          verdict: { kind: 'Text', text: 'Pass' }
        }
      ]
    },
    ...overrides
  };
}

function legacyRow(
  key: string,
  overrides: Partial<ExecutionStepResult> = {}
): ExecutionStepResult {
  return {
    key,
    stepId: 'step-1',
    stepRunId: 'run-1',
    step: 'Voltage Check',
    resultName: 'Voltage',
    result: '5.01',
    low: '--',
    high: '--',
    unit: 'V',
    timestamp: '10:00:00',
    duration: '--',
    verdict: 'Pass',
    ...overrides
  };
}

test('a new result with an unknown StepRun creates the run and keeps one table per resultId', () => {
  const state = createResultLedgerState();
  const outcome = applyResultSnapshot(state, table('r-1'), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(outcome.status, 'applied');
  assert.deepEqual(outcome.createdRun, { stepId: 'step-1', stepRunId: 'run-1' });
  assert.equal(state.tables.length, 1);
  assert.equal(isStepRunActive(state, 'run-1'), true);
  assert.equal(isStepRunRetired(state, 'run-1'), false);

  const duplicate = applyResultSnapshot(state, table('r-1', { stepRunId: 'run-1', tableName: 'Changed' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(duplicate.status, 'duplicate');
  assert.equal(duplicate.createdRun, null);
  assert.equal(state.tables.length, 1);
  assert.equal(state.tables[0].tableName, 'Measurements');
});

test('a result for an already-active StepRun does not create or prune any run', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  registerActiveStepRun(state, 'step-2', 'run-2');
  const first = applyResultSnapshot(state, table('r-1', { stepRunId: 'run-2', stepId: 'step-2' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-2'])
  });
  assert.equal(first.status, 'applied');
  assert.equal(first.createdRun, null);
  assert.deepEqual(first.retiredRuns, []);
  assert.equal(state.tables.length, 1);
  assert.equal(isStepRunActive(state, 'run-1'), true);

  const second = applyResultSnapshot(state, table('r-2', { stepRunId: 'run-2', stepId: 'step-2' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-2'])
  });
  assert.equal(second.status, 'applied');
  assert.equal(state.tables.length, 2);
});

test('the same resultId is idempotent even when replayed for a different StepRun', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  registerActiveStepRun(state, 'step-1', 'run-2');
  applyResultSnapshot(state, table('r-1', { stepRunId: 'run-1' }), { showLastCycleOnly: false });
  const replay = applyResultSnapshot(state, table('r-1', { stepRunId: 'run-2' }), { showLastCycleOnly: false });
  assert.equal(replay.status, 'duplicate');
  assert.equal(state.tables.length, 1);
  assert.equal(state.tables[0].stepRunId, 'run-1');
});

test('last-cycle pruning retires the old run subtree and physically removes its tables', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'parent', 'run-parent');
  registerActiveStepRun(state, 'child', 'run-child');
  registerActiveStepRun(state, 'unrelated', 'run-unrelated');
  applyResultSnapshot(state, table('r-old-parent', { stepRunId: 'run-parent', stepId: 'parent' }), {
    showLastCycleOnly: true
  });
  applyResultSnapshot(state, table('r-old-child', { stepRunId: 'run-child', stepId: 'child' }), {
    showLastCycleOnly: true
  });
  applyResultSnapshot(state, table('r-unrelated', { stepRunId: 'run-unrelated', stepId: 'unrelated' }), {
    showLastCycleOnly: true
  });
  assert.equal(state.tables.length, 3);

  const retired = pruneRepeatedStep(state, 'parent', true, new Set(['parent', 'child']));
  assert.deepEqual(retired.map((run) => run.stepRunId).sort(), ['run-child', 'run-parent']);
  assert.equal(isStepRunRetired(state, 'run-parent'), true);
  assert.equal(isStepRunRetired(state, 'run-child'), true);
  assert.equal(isStepRunRetired(state, 'run-unrelated'), false);
  assert.equal(isStepRunActive(state, 'run-parent'), false);
  assert.deepEqual(state.tables.map((entry) => entry.resultId), ['r-unrelated']);
});

test('late events from a retired StepRun never resurrect it or its tables, even with a new resultId', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  applyResultSnapshot(state, table('r-1', { stepRunId: 'run-1' }), { showLastCycleOnly: true });
  retireStepRunIds(state, ['run-1']);
  assert.equal(state.tables.length, 0);

  const lateNew = applyResultSnapshot(state, table('r-late-new', { stepRunId: 'run-1' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(lateNew.status, 'retired');
  assert.equal(lateNew.createdRun, null);
  assert.equal(state.tables.length, 0);
  assert.equal(isStepRunActive(state, 'run-1'), false);

  const lateReplay = applyResultSnapshot(state, table('r-1', { stepRunId: 'run-1' }), {
    showLastCycleOnly: true
  });
  assert.equal(lateReplay.status, 'retired');
  assert.equal(state.tables.length, 0);

  const lateLegacy = applyLegacyResult(state, legacyRow('legacy-late', { stepRunId: 'run-1' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(lateLegacy.status, 'retired');
  assert.equal(state.legacyResults.length, 0);
});

test('a result that introduces a new StepRun prunes the previous cycle and keeps the new event', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'parent', 'run-parent-old');
  registerActiveStepRun(state, 'child', 'run-child-old');
  // Previous-cycle rows, including one attributed only by stepId.
  state.tables.push(table('r-old-child', { stepRunId: 'run-child-old', stepId: 'child' }));
  state.tables.push(table('r-old-parent', { stepRunId: 'run-parent-old', stepId: 'parent' }));
  state.tables.push(table('r-orphan-step', { stepRunId: '', stepId: 'child' }));
  state.tables.push(table('r-other', { stepRunId: 'run-other', stepId: 'other' }));

  const outcome = applyResultSnapshot(
    state,
    table('r-current', { stepRunId: 'run-parent-current', stepId: 'parent' }),
    {
      showLastCycleOnly: true,
      subtreeStepIds: new Set(['parent', 'child'])
    }
  );
  assert.equal(outcome.status, 'applied');
  assert.deepEqual(outcome.createdRun, { stepId: 'parent', stepRunId: 'run-parent-current' });
  assert.deepEqual(outcome.retiredRuns.map((run) => run.stepRunId).sort(), [
    'run-child-old',
    'run-parent-old'
  ]);
  assert.deepEqual([...outcome.prunedStepIds].sort(), ['child', 'parent']);
  assert.deepEqual(state.tables.map((entry) => entry.resultId).sort(), ['r-current', 'r-other']);
  assert.equal(isStepRunActive(state, 'run-parent-current'), true);
  assert.equal(isStepRunRetired(state, 'run-child-old'), true);
});

test('a new unknown run introduced by a result retires the old subtree and keeps the new table', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'parent', 'run-old');
  registerActiveStepRun(state, 'child', 'run-child-old');
  state.tables.push(table('r-old', { stepRunId: 'run-old', stepId: 'parent' }));
  state.tables.push(table('r-child-old', { stepRunId: 'run-child-old', stepId: 'child' }));

  const outcome = applyResultSnapshot(
    state,
    table('r-new', { stepRunId: 'run-new', stepId: 'parent' }),
    {
      showLastCycleOnly: true,
      subtreeStepIds: new Set(['parent', 'child'])
    }
  );
  assert.equal(outcome.status, 'applied');
  assert.deepEqual(outcome.createdRun, { stepId: 'parent', stepRunId: 'run-new' });
  assert.deepEqual(outcome.retiredRuns.map((run) => run.stepRunId).sort(), [
    'run-child-old',
    'run-old'
  ]);
  assert.deepEqual(state.tables.map((entry) => entry.resultId), ['r-new']);
  assert.equal(isStepRunActive(state, 'run-new'), true);

  const replayOld = applyResultSnapshot(
    state,
    table('r-new-old-replay', { stepRunId: 'run-old', stepId: 'parent' }),
    { showLastCycleOnly: true, subtreeStepIds: new Set(['parent', 'child']) }
  );
  assert.equal(replayOld.status, 'retired');
  assert.deepEqual(state.tables.map((entry) => entry.resultId), ['r-new']);
});

test('with last-cycle off, repeated runs accumulate and result tables are never pruned', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  registerActiveStepRun(state, 'step-1', 'run-2');
  applyResultSnapshot(state, table('r-1', { stepRunId: 'run-1' }), { showLastCycleOnly: false });
  applyResultSnapshot(state, table('r-2', { stepRunId: 'run-2' }), { showLastCycleOnly: false });
  const created = applyResultSnapshot(state, table('r-3', { stepRunId: 'run-3' }), {
    showLastCycleOnly: false,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(created.status, 'applied');
  assert.deepEqual(created.createdRun, { stepId: 'step-1', stepRunId: 'run-3' });
  assert.equal(created.retiredRuns.length, 0);
  assert.equal(state.tables.length, 3);
  assert.equal(isStepRunRetired(state, 'run-1'), false);
  assert.equal(pruneRepeatedStep(state, 'step-1', false, new Set(['step-1'])).length, 0);
  assert.equal(state.tables.length, 3);
});

test('legacy rows stay as fallback only, dedup by key, and coexist with v2 tables', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  const first = applyLegacyResult(state, legacyRow('legacy-1'), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(first.status, 'applied');
  assert.equal(first.createdRun, null);
  assert.equal(state.legacyResults.length, 1);
  const duplicate = applyLegacyResult(state, legacyRow('legacy-1', { result: 'changed' }), {
    showLastCycleOnly: true
  });
  assert.equal(duplicate.status, 'duplicate');
  assert.equal(state.legacyResults.length, 1);
  assert.equal(state.legacyResults[0].result, '5.01');

  const v2 = applyResultSnapshot(state, table('r-1'), { showLastCycleOnly: true });
  assert.equal(v2.status, 'applied');
  assert.equal(state.tables.length, 1);
  assert.equal(state.legacyResults.length, 1);
});

test('last-cycle pruning also removes legacy rows of the retired subtree', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'parent', 'run-parent');
  registerActiveStepRun(state, 'child', 'run-child');
  applyLegacyResult(state, legacyRow('legacy-parent', { stepRunId: 'run-parent', stepId: 'parent' }), {
    showLastCycleOnly: true
  });
  applyLegacyResult(state, legacyRow('legacy-child', { stepRunId: 'run-child', stepId: 'child' }), {
    showLastCycleOnly: true
  });
  applyLegacyResult(state, legacyRow('legacy-other', { stepRunId: 'run-other', stepId: 'other' }), {
    showLastCycleOnly: true
  });
  assert.equal(state.legacyResults.length, 3);
  pruneRepeatedStep(state, 'parent', true, new Set(['parent', 'child']));
  assert.deepEqual(state.legacyResults.map((row) => row.key), ['legacy-other']);
});

test('a legacy row with an unknown StepRun creates it (last-cycle prunes) and a retired run rejects it', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-old');
  state.tables.push(table('r-old', { stepRunId: 'run-old' }));
  const outcome = applyLegacyResult(state, legacyRow('legacy-new', { stepRunId: 'run-new' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(outcome.status, 'applied');
  assert.deepEqual(outcome.createdRun, { stepId: 'step-1', stepRunId: 'run-new' });
  assert.deepEqual(outcome.retiredRuns.map((run) => run.stepRunId), ['run-old']);
  assert.equal(state.tables.length, 0);
  assert.equal(state.legacyResults.length, 1);
  assert.equal(isStepRunActive(state, 'run-new'), true);

  retireStepRunIds(state, ['run-new']);
  const late = applyLegacyResult(state, legacyRow('legacy-late', { stepRunId: 'run-new' }), {
    showLastCycleOnly: true
  });
  assert.equal(late.status, 'retired');
  assert.equal(state.legacyResults.length, 0);
});

test('a legacy row without a StepRun id is kept without creating a run or pruning', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  state.tables.push(table('r-1', { stepRunId: 'run-1' }));
  const outcome = applyLegacyResult(state, legacyRow('legacy-no-run', { stepRunId: '' }), {
    showLastCycleOnly: true,
    subtreeStepIds: new Set(['step-1'])
  });
  assert.equal(outcome.status, 'applied');
  assert.equal(outcome.createdRun, null);
  assert.equal(outcome.retiredRuns.length, 0);
  assert.equal(state.tables.length, 1);
  assert.equal(state.legacyResults.length, 1);
  // Empty run ids are never registered/retired.
  assert.equal(isStepRunRetired(state, ''), false);
  assert.equal(isStepRunActive(state, ''), false);
});

test('retireStepRunsInSteps removes rows attributed by stepId even when their run was never active', () => {
  const state = createResultLedgerState();
  state.tables.push(table('r-orphan', { stepRunId: 'run-unknown', stepId: 'child' }));
  state.legacyResults.push(legacyRow('legacy-orphan', { stepRunId: 'run-unknown', stepId: 'child' }));
  state.tables.push(table('r-keep', { stepRunId: 'run-keep', stepId: 'other' }));
  const retired = retireStepRunsInSteps(state, new Set(['child']));
  assert.equal(retired.length, 0);
  assert.deepEqual(state.tables.map((entry) => entry.resultId), ['r-keep']);
  assert.equal(state.legacyResults.length, 0);
});

test('reset clears tables, legacy rows, dedup sets, active runs and retirement tombstones', () => {
  const state = createResultLedgerState();
  applyResultSnapshot(state, table('r-1'), { showLastCycleOnly: true });
  applyLegacyResult(state, legacyRow('legacy-1', { stepRunId: 'run-legacy' }), { showLastCycleOnly: true });
  retireStepRunIds(state, ['run-1']);
  assert.equal(state.tables.length, 0);
  assert.equal(isStepRunRetired(state, 'run-1'), true);

  resetResultLedger(state);
  assert.equal(state.tables.length, 0);
  assert.equal(state.legacyResults.length, 0);
  assert.equal(state.seenResultIds.size, 0);
  assert.equal(state.seenLegacyKeys.size, 0);
  assert.equal(state.retiredStepRunIds.size, 0);
  assert.equal(state.seenStepRunIds.size, 0);
  assert.equal(state.activeStepRunIds.size, 0);
  assert.equal(state.stepIdByRunId.size, 0);
  assert.equal(isStepRunRetired(state, 'run-1'), false);

  // After reset the same resultId/StepRun id belongs to a brand new run.
  const afterReset = applyResultSnapshot(state, table('r-1'), { showLastCycleOnly: true });
  assert.equal(afterReset.status, 'applied');
  assert.deepEqual(afterReset.createdRun, { stepId: 'step-1', stepRunId: 'run-1' });
  assert.equal(state.tables.length, 1);
});

test('resetting dedup does not leak into another ledger', () => {
  const first = createResultLedgerState();
  const second = createResultLedgerState();
  registerActiveStepRun(first, 'step-1', 'run-1');
  registerActiveStepRun(second, 'step-1', 'run-1');
  applyResultSnapshot(first, table('r-1'), { showLastCycleOnly: true });
  resetResultLedger(first);
  assert.equal(applyResultSnapshot(second, table('r-1'), { showLastCycleOnly: true }).status, 'applied');
  assert.equal(first.tables.length, 0);
  assert.equal(second.tables.length, 1);
});

test('pruning without last-cycle mode is a no-op and unknown non-empty runs without a stepId are not created', () => {
  const state = createResultLedgerState();
  registerActiveStepRun(state, 'step-1', 'run-1');
  state.tables.push(table('r-1', { stepRunId: 'run-1' }));
  assert.deepEqual(pruneRepeatedStep(state, 'step-1', false), []);
  assert.equal(state.tables.length, 1);

  const noStep = applyResultSnapshot(state, table('r-no-step', { stepRunId: 'run-new', stepId: undefined }), {
    showLastCycleOnly: true
  });
  assert.equal(noStep.status, 'applied');
  assert.equal(noStep.createdRun, null);
  assert.equal(isStepRunActive(state, 'run-new'), false);
  assert.equal(state.tables.length, 2);
});
