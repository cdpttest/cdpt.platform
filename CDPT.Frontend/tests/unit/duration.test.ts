import assert from 'node:assert/strict';
import test from 'node:test';
import { formatDurationMs, formatPlanDurationMs } from '../../src/utils/duration.ts';

test('formats completed sub-second step durations as integer milliseconds', () => {
  assert.equal(formatDurationMs(0), '0 ms');
  assert.equal(formatDurationMs(1), '1 ms');
  assert.equal(formatDurationMs(12.4), '12 ms');
  assert.equal(formatDurationMs(999), '999 ms');
  assert.equal(formatDurationMs(999.6), '1000 ms');
});

test('formats durations of at least one second as whole seconds without rounding up', () => {
  assert.equal(formatDurationMs(1000), '1 s');
  assert.equal(formatDurationMs(1999), '1 s');
  assert.equal(formatDurationMs(1999.9), '1 s');
  assert.equal(formatDurationMs(21059), '21 s');
  assert.equal(formatDurationMs(60000), '60 s');
});

test('keeps blank states blank and clamps negative duration to zero', () => {
  assert.equal(formatDurationMs(null), '');
  assert.equal(formatDurationMs(undefined), '');
  assert.equal(formatDurationMs(Number.NaN), '');
  assert.equal(formatDurationMs(Number.POSITIVE_INFINITY), '');
  assert.equal(formatDurationMs(-1), '0 ms');
});

test('keeps the plan-level duration in whole seconds only', () => {
  assert.equal(formatPlanDurationMs(null), '0 s');
  assert.equal(formatPlanDurationMs(999), '0 s');
  assert.equal(formatPlanDurationMs(1500), '1 s');
  assert.equal(formatPlanDurationMs(21059), '21 s');
});
