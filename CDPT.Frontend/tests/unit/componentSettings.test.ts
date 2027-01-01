import assert from 'node:assert/strict';
import test from 'node:test';
import type { SettingParameterDto } from '../../src/types/settings.ts';
import {
  obsoleteComponentDiagnostics,
  resourceFromType,
  unconfiguredComponentResources
} from '../../src/utils/componentSettings.ts';

function parameter(name: string, value: string, overrides: Partial<SettingParameterDto> = {}): SettingParameterDto {
  return {
    name,
    displayName: name,
    typeName: 'string',
    value,
    group: null,
    description: null,
    readOnly: false,
    options: [],
    ...overrides
  };
}

test('resourceFromType creates an independent draft resource with the configured type and name', () => {
  const source = parameter('Gain', '2.5');
  const type = {
    typeName: 'OpenTap.Instrument.Demo',
    displayName: 'Demo Instrument',
    parameters: [source]
  };
  const resource = resourceFromType(type, 'Demo 1');
  assert.equal(resource.typeName, type.typeName);
  assert.equal(resource.displayName, type.displayName);
  assert.equal(resource.name, 'Demo 1');
  assert.equal(resource.enabled, true);
  assert.deepEqual(resource.parameters, [source]);
  assert.notEqual(resource.parameters[0], source);
  resource.parameters[0].value = '9';
  assert.equal(source.value, '2.5');
});

test('unconfiguredComponentResources reports blank resources on enabled list items and scalar components only', () => {
  const blank = parameter('Instrument', ' ', { typeName: 'resource' });
  const scalar = parameter('TesterId', '', { typeName: 'string' });
  const configured = parameter('Dut', 'DutInfo', { typeName: 'resource' });
  assert.deepEqual(unconfiguredComponentResources({
    displayName: 'Bench', isList: false, parameters: [blank, scalar, configured], items: []
  }), ['Bench.Instrument']);

  const item = (name: string, enabled: boolean, value: string) => ({
    name, displayName: name, typeName: 'Plugin', enabled, parameters: [parameter('Dut', value, { typeName: 'resource' })]
  });
  assert.deepEqual(unconfiguredComponentResources({
    displayName: 'Results', isList: true, parameters: [blank],
    items: [item('Active', true, ''), item('Disabled', false, ''), item('Configured', true, 'DutInfo')]
  }), ['Active.Dut']);
  assert.deepEqual(unconfiguredComponentResources({
    displayName: 'Results', isList: true, parameters: [], items: [item('', true, '')]
  }), ['Results.Dut']);
});

test('obsoleteComponentDiagnostics retains only obsolete notices', () => {
  assert.deepEqual(obsoleteComponentDiagnostics([
    'Plugin type is obsolete; use NewPlugin',
    'Parameter Gain is read-only',
    'obsolete format'
  ]), ['Plugin type is obsolete; use NewPlugin', 'obsolete format']);
  assert.deepEqual(obsoleteComponentDiagnostics(null), []);
});
