import test from 'node:test';
import assert from 'node:assert/strict';
import { AnnotationWriteTracker, SerialTaskQueue } from '../../src/utils/annotationWrites.ts';

test('a failed annotation write stays on its own field while another field succeeds', () => {
  const tracker = new AnnotationWriteTracker();
  const failing = tracker.begin('step-a', 'Delay');
  const succeeding = tracker.begin('step-a', 'Other');
  tracker.succeed(succeeding);
  tracker.fail(failing, 'Delay must be positive');
  assert.equal(tracker.errorFor('step-a', 'Delay'), 'Delay must be positive');
  assert.equal(tracker.errorFor('step-a', 'Other'), '');
  assert.equal(tracker.hasErrors('step-a'), true);
  assert.equal(tracker.pendingCount('step-a'), 0);
});

test('a delayed stale response cannot overwrite or clear a newer write to the same field', () => {
  const tracker = new AnnotationWriteTracker();
  const old = tracker.begin('step-a', 'Nested.Name');
  const current = tracker.begin('step-a', 'Nested.Name');
  assert.equal(tracker.succeed(current), true);
  assert.equal(tracker.fail(old, 'old failure'), false);
  assert.equal(tracker.errorFor('step-a', 'Nested.Name'), '');
  assert.equal(tracker.pendingFor('step-a', 'Nested.Name'), false);
});

test('another step error cannot be promoted or cleared by the selected step', () => {
  const tracker = new AnnotationWriteTracker();
  const other = tracker.begin('step-b', 'Delay');
  tracker.fail(other, 'bad value');
  tracker.begin('step-a', 'Delay');
  assert.equal(tracker.hasErrors('step-a'), false);
  assert.equal(tracker.pendingCount('step-a'), 1);
  assert.deepEqual(Object.keys(tracker.statesFor('step-a')), ['Delay']);
  tracker.forgetSteps(new Set(['step-a']));
  assert.equal(tracker.errorFor('step-b', 'Delay'), '');
  assert.equal(tracker.pendingCount(), 1);
});

test('a failed draft is no longer pending and can be retried without leaking an old result', () => {
  const tracker = new AnnotationWriteTracker();
  const first = tracker.begin('step-a', 'Delay');
  tracker.fail(first, 'rejected');
  assert.equal(tracker.pendingFor('step-a', 'Delay'), false);
  assert.equal(tracker.errorFor('step-a', 'Delay'), 'rejected');
  const retry = tracker.begin('step-a', 'Delay');
  assert.equal(tracker.errorFor('step-a', 'Delay'), 'rejected');
  tracker.succeed(retry);
  assert.equal(tracker.errorFor('step-a', 'Delay'), '');
  assert.equal(tracker.hasErrors('step-a'), false);
});

test('annotation writes execute in submission order and a failure does not block the queue', async () => {
  const queue = new SerialTaskQueue();
  const events: string[] = [];
  let release!: () => void;
  const first = queue.enqueue(async () => {
    events.push('first-start');
    await new Promise<void>((resolve) => { release = resolve; });
    events.push('first-fail');
    throw new Error('rejected');
  });
  const second = queue.enqueue(async () => { events.push('second'); return 'saved'; });
  await Promise.resolve();
  assert.deepEqual(events, ['first-start']);
  release();
  await assert.rejects(first, /rejected/);
  assert.equal(await second, 'saved');
  assert.deepEqual(events, ['first-start', 'first-fail', 'second']);
});
