import test from 'node:test';
import assert from 'node:assert/strict';
import { resolveDebugStepPointerId } from '../../src/utils/debugStepPointer.ts';

test('the pointer follows the running step and keeps its position between steps', () => {
  const running = { state: 'running', currentStepId: 'step-a', pausedAtStepId: null };
  assert.equal(resolveDebugStepPointerId(running), 'step-a');
  assert.equal(resolveDebugStepPointerId({ ...running, currentStepId: null }), null);
  assert.equal(resolveDebugStepPointerId({ ...running, currentStepId: 'step-b' }), 'step-b');
});

test('a paused target is the step that will run next and wins over the current step', () => {
  assert.equal(resolveDebugStepPointerId({
    state: 'paused',
    currentStepId: 'step-a',
    pausedAtStepId: 'step-b'
  }), 'step-b');
  assert.equal(resolveDebugStepPointerId({
    state: 'paused',
    currentStepId: null,
    pausedAtStepId: 'step-b'
  }), 'step-b');
  assert.equal(resolveDebugStepPointerId({
    state: 'running',
    currentStepId: 'step-c',
    pausedAtStepId: 'step-b'
  }), 'step-c', 'leaving pause follows the running step, not a stale paused target');
});

test('starting has no pointer until a step is announced, and terminal states never show one', () => {
  assert.equal(resolveDebugStepPointerId({ state: 'starting', currentStepId: null, pausedAtStepId: null }), null);
  for (const state of ['idle', 'completed', 'failed', 'aborted', 'terminated']) {
    assert.equal(resolveDebugStepPointerId({
      state,
      currentStepId: 'step-a',
      pausedAtStepId: 'step-b'
    }), null, `${state} must not retain the arrow`);
  }
});
