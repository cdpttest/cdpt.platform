import assert from 'node:assert/strict';
import test from 'node:test';
import { buildPlanIssueBannerSignature, isPlanIssueBannerVisible } from '../../src/utils/planIssueBanner.ts';

const issue = { stepId: 'step-1', message: "Instr: resource 'Missing' does not exist.", parameter: 'Instr' };

test('resource issue banner has no signature without an active issue', () => {
  assert.equal(buildPlanIssueBannerSignature('Plan.TapPlan', []), '');
});

test('resource issue banner identity distinguishes plans and issue members', () => {
  const first = buildPlanIssueBannerSignature('First.TapPlan', [issue]);
  const second = buildPlanIssueBannerSignature('Second.TapPlan', [issue]);
  const otherParameter = buildPlanIssueBannerSignature('First.TapPlan', [{ ...issue, parameter: 'Other' }]);
  const otherStep = buildPlanIssueBannerSignature('First.TapPlan', [{ ...issue, stepId: 'step-2' }]);
  assert.notEqual(first, second);
  assert.notEqual(first, otherParameter);
  assert.notEqual(first, otherStep);
});

test('closing a resource issue banner hides only the alert the user dismissed', () => {
  const first = buildPlanIssueBannerSignature('First.TapPlan', [issue]);
  const next = buildPlanIssueBannerSignature('Second.TapPlan', [issue]);
  assert.equal(isPlanIssueBannerVisible(first, ''), true);
  assert.equal(isPlanIssueBannerVisible(first, first), false);
  assert.equal(isPlanIssueBannerVisible(next, first), true);
  assert.equal(isPlanIssueBannerVisible('', first), false);
});
