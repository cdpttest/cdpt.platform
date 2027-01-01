import assert from 'node:assert/strict';
import test from 'node:test';
import type { SettingParameterDto } from '../../src/types/settings.ts';
import { updateSettingParameter } from '../../src/utils/settingParameters.ts';

const resourceParameter: SettingParameterDto = {
  name: 'DutInformation',
  displayName: 'DUT Information',
  typeName: 'resource',
  value: 'DutInfo',
  group: null,
  description: null,
  readOnly: false,
  options: [],
  resourceTypeName: 'OpenTap.Plugins.DutInformation',
  resourceName: 'DutInfo'
};

test('resource selection updates both the displayed value and the serialized reference', () => {
  const [updated] = updateSettingParameter([resourceParameter], 'DutInformation', 'DutInfo2');
  assert.equal(updated.value, 'DutInfo2');
  assert.equal(updated.resourceName, 'DutInfo2');
});

test('clearing a resource clears both the displayed value and the serialized reference', () => {
  const [updated] = updateSettingParameter([resourceParameter], 'DutInformation', '');
  assert.equal(updated.value, '');
  assert.equal(updated.resourceName, '');
});

test('scalar updates do not add a resource reference or modify unrelated parameters', () => {
  const other = { ...resourceParameter, name: 'Other' };
  const scalar: SettingParameterDto = {
    ...resourceParameter,
    name: 'LogLevel',
    typeName: 'string',
    value: 'Info',
    resourceName: null
  };
  const updated = updateSettingParameter([resourceParameter, scalar, other], 'LogLevel', 'Debug');
  assert.equal(updated[0], resourceParameter);
  assert.equal(updated[1].value, 'Debug');
  assert.equal(updated[1].resourceName, null);
  assert.equal(updated[2], other);
});
