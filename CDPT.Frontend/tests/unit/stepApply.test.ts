import assert from 'node:assert/strict';
import test from 'node:test';
import { buildApplyStepParameters, hasResourceSelection, isResourceParameterType, unresolvedResourceNames } from '../../src/utils/stepApply.ts';

const parameters = [
  { name: 'Instr', typeName: 'resource', value: '' },
  { name: 'Slots', typeName: 'resource-list', value: '["A"]' },
  { name: 'Name', typeName: 'string', value: 'Needs Instrument' },
  { name: 'DelayMs', typeName: 'int', value: '10' },
  { name: 'Mode', typeName: 'enabled', value: 'True' }
];
const unresolved = new Set(['Instr']);

test('resource kinds are explicit and scalar kinds are not resource fields', () => {
  assert.equal(isResourceParameterType('resource'), true);
  assert.equal(isResourceParameterType('resource-list'), true);
  assert.equal(isResourceParameterType('string'), false);
  assert.equal(isResourceParameterType('enabled'), false);
});

test('untouched unresolved resources are omitted while valid resources keep their re-apply behavior', () => {
  const payload = buildApplyStepParameters(parameters, { Instr: '', Slots: '["A"]' }, new Set());
  assert.deepEqual(payload, [
    { parameter: 'Instr', value: '', userSelected: false },
    { parameter: 'Slots', value: '["A"]', userSelected: false },
    { parameter: 'Mode', value: 'True' }
  ]);
  assert.deepEqual(buildApplyStepParameters(parameters, { Instr: '', Slots: '["A"]' }, new Set(), unresolved), [
    { parameter: 'Slots', value: '["A"]', userSelected: false },
    { parameter: 'Mode', value: 'True' }
  ]);
});

test('issue parameter names are scoped to their own Step', () => {
  const issues = [
    { stepId: 'step-a', parameter: 'Instr' },
    { stepId: 'step-a', parameter: null },
    { stepId: 'step-b', parameter: 'Other' }
  ];
  assert.deepEqual([...unresolvedResourceNames(issues, 'step-a')], ['Instr']);
  assert.deepEqual([...unresolvedResourceNames(issues, 'step-c')], []);
  assert.deepEqual([...unresolvedResourceNames(null, 'step-a')], []);
});

test('only the resource explicitly chosen by the operator is marked selected', () => {
  const payload = buildApplyStepParameters(
    parameters,
    { Instr: 'InstDemo2', Slots: '["A"]', Name: 'Renamed' },
    new Set(['Instr']),
    unresolved
  );
  assert.deepEqual(payload, [
    { parameter: 'Instr', value: 'InstDemo2', userSelected: true },
    { parameter: 'Slots', value: '["A"]', userSelected: false },
    { parameter: 'Name', value: 'Renamed' },
    { parameter: 'Mode', value: 'True' }
  ]);
});

test('scalar edits preserve the original apply rules and never carry a resource flag', () => {
  const payload = buildApplyStepParameters(
    parameters,
    { Instr: '', Slots: '["A"]', DelayMs: '27', Mode: 'True' },
    new Set(),
    unresolved
  );
  assert.deepEqual(payload, [
    { parameter: 'Slots', value: '["A"]', userSelected: false },
    { parameter: 'DelayMs', value: '27' },
    { parameter: 'Mode', value: 'True' }
  ]);
});

test('clearing a previously selected resource does not claim a valid selection', () => {
  const payload = buildApplyStepParameters(parameters, { Instr: '', Slots: '' }, new Set(), unresolved);
  assert.deepEqual(payload, [
    { parameter: 'Slots', value: '', userSelected: false },
    { parameter: 'Mode', value: 'True' }
  ]);
});

test('empty lists, blank values and malformed brackets never count as resource selections', () => {
  for (const value of ['', '   ', '[]', '[ ]', '[""]', '[" ", null]', '[', '["unterminated]', ',', ' , ']) {
    assert.equal(hasResourceSelection(value), false, JSON.stringify(value));
  }
});

test('non-empty scalar, CSV and serialized list values count as resource selections', () => {
  for (const value of ['InstDemo2', ' InstDemo2 ', 'A, B', '["A"]', '["unterminated"]', '[1]', '[{"name":"A"}]']) {
    assert.equal(hasResourceSelection(value), true, value);
  }
});
