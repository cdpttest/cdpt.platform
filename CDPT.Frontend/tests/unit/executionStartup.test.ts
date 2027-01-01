import test from 'node:test';
import assert from 'node:assert/strict';
import { resolveExecutionStartupPhase } from '../../src/utils/executionStartup.ts';

test('a pending start without a confirmed run is loading', () => {
  assert.equal(resolveExecutionStartupPhase({ pending: true, hasRun: false, error: '' }), 'loading');
});

test('a confirmed run clears the loading state even before the intent is released', () => {
  assert.equal(resolveExecutionStartupPhase({ pending: true, hasRun: true, error: '' }), 'idle');
  assert.equal(resolveExecutionStartupPhase({ pending: false, hasRun: true, error: '' }), 'idle');
});

test('an ambiguous start error shows error instead of loading and remains retryable', () => {
  assert.equal(resolveExecutionStartupPhase({ pending: true, hasRun: false, error: '503' }), 'error');
});

test('clearing the error for a retry returns the same intent to loading', () => {
  assert.equal(resolveExecutionStartupPhase({ pending: true, hasRun: false, error: '' }), 'loading');
});

test('a final start error is shown even after the pending intent is discarded', () => {
  assert.equal(resolveExecutionStartupPhase({ pending: false, hasRun: false, error: '400' }), 'error');
});

test('no start and no error leaves the normal progress display alone', () => {
  assert.equal(resolveExecutionStartupPhase({ pending: false, hasRun: false, error: '' }), 'idle');
});
