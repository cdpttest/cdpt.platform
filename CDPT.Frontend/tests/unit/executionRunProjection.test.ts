import test from 'node:test';
import assert from 'node:assert/strict';
import {
  projectFinishedRun,
  resolveLatestCycleVerdict,
  type FinalRunVerdict,
  type FinishRunProjectionInput
} from '../../src/utils/executionRunProjection.ts';

const leaf = (status: 'Idle' | 'Running' | 'Pass' | 'Fail' | 'Abort' | 'Inconclusive' | 'NotSet') => ({ isLeaf: true, status });
const result = (verdict: string) => ({ verdict });
function project(overrides: Partial<FinishRunProjectionInput> = {}) {
  return projectFinishedRun({
    runState: 'Completed',
    finalVerdict: 'Pass',
  showLastCycleOnly: false,
    testItems: [],
    stepResults: [],
    ...overrides
  });
}

test('last-cycle rule is ignored outside last-cycle mode', () => {
  const input = { testItems: [leaf('Pass')], stepResults: [result('Fail')] };
  assert.equal(resolveLatestCycleVerdict(input.testItems, input.stepResults), 'Pass');
  assert.equal(project({ finalVerdict: 'Fail', ...input }).finalVerdict, 'Fail');
});

test('last-cycle rule recomputes only a Fail verdict', () => {
  const testItems = [leaf('Pass')];
  const stepResults = [result('Fail')];
assert.equal(project({ finalVerdict: 'Fail', showLastCycleOnly: true, testItems, stepResults }).finalVerdict, 'Pass');
assert.equal(project({ finalVerdict: 'Abort', showLastCycleOnly: true, testItems, stepResults }).finalVerdict, 'Abort');
});

test('last-cycle recomputation falls back to Fail when the latest cycle has no verdict', () => {
assert.equal(project({ finalVerdict: 'Fail', showLastCycleOnly: true }).finalVerdict, 'Fail');
});

test('terminal leaf statuses shadow collected result verdicts', () => {
  assert.equal(resolveLatestCycleVerdict([leaf('Pass')], [result('Abort'), result('Fail')]), 'Pass');
  assert.equal(resolveLatestCycleVerdict([leaf('Idle')], [result('Abort'), result('Fail')]), 'Abort');
});

test('latest-cycle verdict priority is Abort, Fail, Inconclusive, Pass', () => {
  assert.equal(resolveLatestCycleVerdict([leaf('Pass'), leaf('Inconclusive'), leaf('Fail'), leaf('Abort')], []), 'Abort');
  assert.equal(resolveLatestCycleVerdict([leaf('Pass'), leaf('Inconclusive'), leaf('Fail')], []), 'Fail');
  assert.equal(resolveLatestCycleVerdict([leaf('Pass'), leaf('Inconclusive')], []), 'Inconclusive');
  assert.equal(resolveLatestCycleVerdict([leaf('Pass')], []), 'Pass');
  assert.equal(resolveLatestCycleVerdict([], []), undefined);
});

test('explicit final verdict wins over summary fallback', () => {
  const projection = project({
    runState: 'Terminated',
    finalVerdict: 'Pass',
    stepResults: [result('Fail'), result('Abort')]
  });
  assert.equal(projection.finalVerdict, 'Pass');
  assert.equal(projection.summaryVerdict, 'Pass');
});

test('summary fallback prioritizes terminated/aborted, failed, passed, inconclusive in order', () => {
  const cases: [string, string[], FinalRunVerdict][] = [
    ['Terminated', [], 'Abort'],
    ['Completed', ['Fail', 'Abort', 'Pass'], 'Abort'],
    ['Completed', ['Inconclusive', 'Fail', 'Pass'], 'Fail'],
    ['Completed', ['Inconclusive', 'Pass'], 'Pass'],
    ['Completed', ['Inconclusive'], 'Inconclusive'],
    ['Completed', [], 'Inconclusive'],
    ['Ready', [], 'Pass']
  ];
  for (const [runState, verdicts, expected] of cases) {
    assert.equal(project({ runState, finalVerdict: undefined, stepResults: verdicts.map(result) }).summaryVerdict, expected);
  }
});

test('explicit Pass on a terminated run still closes Running rows as Abort', () => {
  const testItems = [leaf('Running'), leaf('Pass'), { isLeaf: false, status: 'Running' as const }];
  const before = structuredClone(testItems);
  const projection = project({ runState: 'Terminated', finalVerdict: 'Pass', testItems });
  assert.equal(projection.summaryVerdict, 'Pass');
  assert.equal(projection.runningItemStatus, 'Abort');
  assert.deepEqual(testItems, before);
});

test('inconclusive and failing terminals choose the matching Running-row cleanup', () => {
  assert.equal(project({ finalVerdict: 'Inconclusive' }).runningItemStatus, 'Inconclusive');
  assert.equal(project({ finalVerdict: 'Fail' }).runningItemStatus, 'Fail');
  assert.equal(project({ finalVerdict: 'Pass' }).runningItemStatus, 'Fail');
  assert.equal(project({ finalVerdict: 'Abort' }).runningItemStatus, 'Abort');
  assert.equal(project({ finalVerdict: 'Pass', runState: 'Terminated' }).runningItemStatus, 'Abort');
});

test('projection leaves caller inputs untouched and returns only projected values', () => {
  const input = {
    runState: 'Completed',
    finalVerdict: 'Fail' as const,
    showLastCycleOnly: true,
    testItems: [leaf('Pass')],
    stepResults: [result('Fail')]
  };
  const copied = structuredClone(input);
  assert.deepEqual(projectFinishedRun(input), {
    finalVerdict: 'Pass',
    summaryVerdict: 'Pass',
    runningItemStatus: 'Fail'
  });
  assert.deepEqual(input, copied);
});
