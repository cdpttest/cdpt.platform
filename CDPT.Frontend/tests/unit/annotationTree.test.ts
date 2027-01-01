import assert from 'node:assert/strict';
import test from 'node:test';
import { findAnnotationByPath, markAnnotationChoice } from '../../src/utils/annotationTree.ts';
import type { AuthoringAnnotationNode } from '../../src/types/authoring.ts';

function node(name: string, extra: Partial<AuthoringAnnotationNode> = {}): AuthoringAnnotationNode {
  return {
    name, displayName: name, description: null, group: null, order: 0, collapsed: false,
    readOnly: false, visible: true, enabled: true, errors: [], kind: 'string', value: null,
    valueTypeName: null, unit: null, options: null, members: null, enabledValue: null,
    ...extra
  };
}

test('finds a resource annotation by its write-tracker path, including nested members', () => {
  const resource = node('Instr', { resourceCandidates: [] });
  const root = node('Parent', { members: [node('Delay'), resource] });
  assert.equal(findAnnotationByPath([root], 'Parent.Instr'), resource);
  assert.equal(findAnnotationByPath([root], 'Instr'), null);
  assert.equal(findAnnotationByPath([root], 'Parent.Missing'), null);
});

test('marks only the locally chosen option as selected without changing identity or value type', () => {
  const resource = node('Instr', {
    value: 'Missing', resourceCandidates: ['Missing', 'InstDemo2'],
    options: [
      { id: '0', value: 'Missing', displayName: 'Missing', description: null, selected: true },
      { id: '1', value: 'InstDemo2', displayName: 'InstDemo2', description: null, selected: false }
    ]
  });
  markAnnotationChoice(resource, 'InstDemo2');
  assert.equal(resource.value, 'InstDemo2');
  assert.deepEqual(resource.options?.map((option) => option.selected), [false, true]);
});
