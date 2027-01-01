import test from 'node:test';
import assert from 'node:assert/strict';
import { isPlanSaved } from '../../src/utils/planSave.ts';

test('only a confirmed saved plan allows dependent Debug, close or refresh work', () => {
  assert.equal(isPlanSaved({ status: 'saved', fileName: 'Flow.TapPlan' }), true);
  assert.equal(isPlanSaved({ status: 'failed' }), false);
  assert.equal(isPlanSaved({ status: 'invalid' }), false);
  assert.equal(isPlanSaved({ status: 'cancelled' }), false);
  assert.equal(isPlanSaved(null), false);
  assert.equal(isPlanSaved(undefined), false);
});
