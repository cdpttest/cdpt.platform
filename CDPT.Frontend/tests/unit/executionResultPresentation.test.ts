import test from 'node:test';
import assert from 'node:assert/strict';
import {
  columnTextAlign,
  columnsSignature,
  deriveStepResults,
  formatResultTimestamp,
  isVerdictColumn,
  legacyRowCell,
  parseExecutionVerdict,
  parseResultCell,
  parseResultEventPayload,
  parseResultTableSnapshotPayload,
  resultCellText,
  selectMainResultSchema,
  semanticMeasurementToStepResult,
  type ResultTableDisplay
} from '../../src/utils/executionResultPresentation.ts';
import type {
  ExecutionStepResult,
  ResultCell,
  ResultTableSnapshot
} from '../../src/types/execution.ts';

function measurementPayload(overrides: Record<string, unknown> = {}) {
  return {
    schemaVersion: '2.0',
    resultId: 'r-1',
    stepRunId: 'run-1',
    stepId: 'step-1',
    stepName: 'Voltage Check',
    tableName: 'Measurements',
    timestamp: '2026-12-30T10:00:00Z',
    sourceColumns: [
      { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
      { key: 'value', title: 'Value', valueKind: 'Number', role: 'Value' },
      { key: 'low', title: 'Low', valueKind: 'Number', role: 'LowerLimit' },
      { key: 'high', title: 'High', valueKind: 'Number', role: 'UpperLimit' },
      { key: 'unit', title: 'Unit', valueKind: 'Text', role: 'Unit' },
      { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' },
      { key: 'comment', title: 'Comment', valueKind: 'Text', role: 'Comment' }
    ],
    sourceRows: [
      [
        { kind: 'Text', text: 'Voltage' },
        { kind: 'Number', number: 5.01 },
        { kind: 'Number', number: 4.5 },
        { kind: 'Number', number: 5.5 },
        { kind: 'Text', text: 'V' },
        { kind: 'Text', text: 'Pass' },
        { kind: 'Text', text: 'ok' }
      ]
    ],
    semanticMeasurements: [
      {
        name: 'Voltage',
        value: { kind: 'Number', number: 5.01 },
        low: { kind: 'Number', number: 4.5 },
        high: { kind: 'Number', number: 5.5 },
        unit: 'V',
        verdict: 'Pass',
        comment: 'ok',
        sourceRowIndex: 0
      }
    ],
    display: {
      renderer: 'Measurement',
      columns: [
        { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
        { key: 'value', title: 'Value', valueKind: 'Number', role: 'Value' },
        { key: 'low', title: 'Low', valueKind: 'Number', role: 'LowerLimit' },
        { key: 'high', title: 'High', valueKind: 'Number', role: 'UpperLimit' },
        { key: 'unit', title: 'Unit', valueKind: 'Text', role: 'Unit' },
        { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' },
        { key: 'comment', title: 'Comment', valueKind: 'Text', role: 'Comment' }
      ],
      rows: [
        {
          name: { kind: 'Text', text: 'Voltage' },
          value: { kind: 'Number', number: 5.01 },
          low: { kind: 'Number', number: 4.5 },
          high: { kind: 'Number', number: 5.5 },
          unit: { kind: 'Text', text: 'V' },
          verdict: { kind: 'Text', text: 'Pass' },
          comment: { kind: 'Text', text: 'ok' }
        }
      ]
    },
    // legacy fields are still present on the wire
    columns: [{ key: 'legacy' }],
    rows: [{ resultName: 'Voltage', value: '5.01' }],
    ...overrides
  };
}

function tableSnapshot(
  resultId: string,
  overrides: Partial<ResultTableSnapshot> = {}
): ResultTableSnapshot {
  const display: ResultTableDisplay = {
    renderer: 'Measurement',
    columns: [
      { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
      { key: 'value', title: 'Value', valueKind: 'Number', role: 'Value' },
      { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' }
    ],
    rows: [
      {
        name: { kind: 'Text', text: 'Voltage' },
        value: { kind: 'Number', number: 5.01 },
        verdict: { kind: 'Text', text: 'Pass' }
      }
    ]
  };
  return {
    schemaVersion: '2.0',
    resultId,
    stepRunId: 'run-1',
    stepId: 'step-1',
    stepName: 'Voltage Check',
    tableName: 'Measurements',
    timestamp: '2026-12-30T10:00:00Z',
    sourceColumns: [],
    sourceRows: [],
    semanticMeasurements: [
      {
        name: 'Voltage',
        value: { kind: 'Number', number: 5.01 },
        low: { kind: 'Number', number: 4.5 },
        high: { kind: 'Number', number: 5.5 },
        unit: 'V',
        verdict: 'Pass',
        sourceRowIndex: 0
      }
    ],
    display,
    ...overrides
  };
}

test('parses additive v2 payload with generic columns, source data and legacy fields ignored', () => {
  const table = parseResultTableSnapshotPayload(measurementPayload());
  assert.ok(table);
  assert.equal(table!.schemaVersion, '2.0');
  assert.equal(table!.resultId, 'r-1');
  assert.equal(table!.stepRunId, 'run-1');
  assert.equal(table!.stepId, 'step-1');
  assert.equal(table!.stepName, 'Voltage Check');
  assert.equal(table!.tableName, 'Measurements');
  assert.equal(table!.sourceColumns.length, 7);
  assert.deepEqual(table!.sourceRows[0][1], { kind: 'Number', number: 5.01 });
  assert.equal(table!.semanticMeasurements![0].verdict, 'Pass');
  assert.equal(table!.semanticMeasurements![0].comment, 'ok');
  assert.equal(table!.semanticMeasurements![0].sourceRowIndex, 0);
  assert.equal(table!.display.renderer, 'Measurement');
  assert.deepEqual(table!.display.rows[0].value, { kind: 'Number', number: 5.01 });
  assert.deepEqual(table!.display.columns.map((column) => column.key), [
    'name', 'value', 'low', 'high', 'unit', 'verdict', 'comment'
  ]);
});

test('accepts schema version 2 alias and preserves Integer precision, Boolean, DateTime and Unknown cells', () => {
  const payload = measurementPayload({
    schemaVersion: '2',
    resultId: 'r-big',
    semanticMeasurements: [
      { name: 'Counter', value: { kind: 'Integer', integerText: '123456789012345678901234567890' }, unit: '', verdict: 'Pass', sourceRowIndex: 0 },
      { name: 'Flag', value: { kind: 'Boolean', boolean: false }, unit: '', verdict: 'Fail', sourceRowIndex: 1 },
      { name: 'When', value: { kind: 'DateTime', text: '2026-12-30T10:00:00Z' }, unit: '', verdict: 'Inconclusive', sourceRowIndex: 2 }
    ]
  });
  const table = parseResultTableSnapshotPayload(payload);
  assert.ok(table);
  assert.equal(table!.schemaVersion, '2.0');
  assert.deepEqual(table!.semanticMeasurements![0].value, {
    kind: 'Integer',
    integerText: '123456789012345678901234567890'
  });
  assert.equal(resultCellText(table!.semanticMeasurements![0].value), '123456789012345678901234567890');
  assert.equal(resultCellText(table!.semanticMeasurements![1].value), 'False');
  assert.equal(resultCellText(table!.semanticMeasurements![2].value), '2026-12-30T10:00:00Z');
});

test('rejects malformed or non-v2 envelopes and falls back to legacy rows', () => {
  assert.equal(parseResultTableSnapshotPayload(null), null);
  assert.equal(parseResultTableSnapshotPayload(measurementPayload({ schemaVersion: '1.0' })), null);
  assert.equal(parseResultTableSnapshotPayload(measurementPayload({ resultId: '  ' })), null);

  const legacy = {
    schemaVersion: '1.0',
    stepId: 'step-1',
    stepRunId: 'run-1',
    rows: [{ resultName: 'Voltage', value: '5.01', verdict: 'Pass' }, { resultName: 'Current', value: '1.2' }]
  };
  const parsed = parseResultEventPayload(legacy);
  assert.equal(parsed.kind, 'legacy');
  if (parsed.kind === 'legacy') assert.equal(parsed.rows.length, 2);

  const single = parseResultEventPayload({ resultName: 'Single', value: '1' });
  assert.equal(single.kind, 'legacy');
  if (single.kind === 'legacy') assert.equal(single.rows.length, 1);

  const v2 = parseResultEventPayload(measurementPayload());
  assert.equal(v2.kind, 'v2');
});

test('synthesizes display data when the backend omits columns', () => {
  const measurement = parseResultTableSnapshotPayload(measurementPayload({ display: undefined }));
  assert.ok(measurement);
  assert.equal(measurement!.display.renderer, 'Measurement');
  assert.equal(measurement!.display.columns.length, 7);
  assert.equal(measurement!.display.columns[0].role, 'Name');
  assert.deepEqual(measurement!.display.rows[0].value, { kind: 'Number', number: 5.01 });
  assert.equal(resultCellText(measurement!.display.rows[0].low), '4.5');

  const generic = parseResultTableSnapshotPayload(
    measurementPayload({
      resultId: 'r-table',
      semanticMeasurements: [],
      display: undefined
    })
  );
  assert.ok(generic);
  assert.equal(generic!.display.renderer, 'Table');
  assert.equal(generic!.display.columns.length, 7);
  assert.deepEqual(generic!.display.rows[0].value, { kind: 'Number', number: 5.01 });
});

test('projects source rows positionally when display columns exist but rows are omitted', () => {
  const payload = measurementPayload({
    display: {
      renderer: 'Table',
      columns: measurementPayload().display.columns
    }
  });
  const table = parseResultTableSnapshotPayload(payload);
  assert.ok(table);
  assert.equal(table!.display.renderer, 'Table');
  assert.equal(table!.display.rows.length, 1);
  assert.deepEqual(table!.display.rows[0].value, { kind: 'Number', number: 5.01 });
  assert.equal(resultCellText(table!.display.rows[0].verdict), 'Pass');
});

test('malformed cells and columns degrade safely without dropping the table', () => {
  const payload = measurementPayload({
    display: {
      renderer: 'Table',
      columns: [
        { key: 'ok', title: 'OK', valueKind: 'Number' },
        { key: '', title: 'No key', valueKind: 'Text' },
        'not-a-column',
        { key: 'odd', title: 'Odd', valueKind: 'SomethingNew' },
        { key: 'nil', title: 'Nil', valueKind: 'Null' }
      ],
      rows: [{ ok: { kind: 'Number', number: 5.01 }, odd: 'raw', nil: null, extra: { kind: 'Text', text: 'ignored' } }]
    }
  });
  const table = parseResultTableSnapshotPayload(payload);
  assert.ok(table);
  assert.deepEqual(table!.display.columns.map((column) => column.key), ['ok', 'odd', 'nil']);
  assert.equal(resultCellText(table!.display.rows[0].ok), '5.01');
  assert.equal(resultCellText(table!.display.rows[0].odd), 'raw');
  assert.deepEqual(table!.display.rows[0].nil, { kind: 'Null' });
  assert.equal(Object.hasOwn(table!.display.rows[0], 'extra'), false);
});

test('typed cell text is culture-invariant and Null uses the placeholder', () => {
  assert.equal(resultCellText({ kind: 'Number', number: 5.01 }), '5.01');
  assert.equal(resultCellText({ kind: 'Number', number: 1000 }), '1000');
  assert.equal(resultCellText({ kind: 'Number', number: -3.4028234663852886e38 }), '-340282346638529000000000000000000000000');
  assert.equal(resultCellText({ kind: 'Number', number: 3.4028234663852886e38 }), '340282346638529000000000000000000000000');
  assert.equal(resultCellText({ kind: 'Number', number: 1.2345678901234567e-8 }), '0.0000000123456789012346');
  assert.equal(resultCellText({ kind: 'Number', number: Number.NaN }), '—');
  assert.equal(resultCellText({ kind: 'Integer', integerText: '99999999999999999999' }), '99999999999999999999');
  assert.equal(resultCellText({ kind: 'Integer', number: 7 } as ResultCell), '7');
  assert.equal(resultCellText({ kind: 'Boolean', boolean: true }), 'True');
  assert.equal(resultCellText({ kind: 'Boolean' } as ResultCell, '?'), '?');
  assert.equal(resultCellText({ kind: 'Text', text: 'abc' }), 'abc');
  assert.equal(resultCellText({ kind: 'Text' }, 'fallback'), '');
  assert.equal(resultCellText({ kind: 'DateTime', text: '2026-12-30T10:00:00Z' }), '2026-12-30T10:00:00Z');
  assert.equal(resultCellText({ kind: 'Unknown', text: 'odd' }), 'odd');
  assert.equal(resultCellText({ kind: 'Unknown', text: '' }, 'n/a'), 'n/a');
  assert.equal(resultCellText({ kind: 'Null' }, ''), '');
  assert.equal(resultCellText(null), '—');
  assert.deepEqual(parseResultCell({ kind: 'integer', number: 12 }), { kind: 'Integer', integerText: '12' });
  assert.deepEqual(parseResultCell({ kind: 'Number', number: 'bad', text: '~' }), { kind: 'Unknown', text: '~', typeName: undefined });
  assert.deepEqual(parseResultCell({ kind: 'TotallyNew', text: 'raw', typeName: 'X' }), { kind: 'Unknown', text: 'raw', typeName: 'X' });
  assert.deepEqual(parseResultCell('plain'), { kind: 'Text', text: 'plain' });
  assert.deepEqual(parseResultCell(42), { kind: 'Number', number: 42 });
  assert.deepEqual(parseResultCell(undefined), { kind: 'Null' });
});

test('verdict parsing maps backend labels and tolerates unknown values', () => {
  assert.equal(parseExecutionVerdict('Pass'), 'Pass');
  assert.equal(parseExecutionVerdict('passed'), 'Pass');
  assert.equal(parseExecutionVerdict('FAILED'), 'Fail');
  assert.equal(parseExecutionVerdict('error'), 'Abort');
  assert.equal(parseExecutionVerdict('terminated'), 'Abort');
  assert.equal(parseExecutionVerdict('inconclusive'), 'Inconclusive');
  assert.equal(parseExecutionVerdict('NotSet'), 'NotSet');
  assert.equal(parseExecutionVerdict(''), 'NotSet');
  assert.equal(parseExecutionVerdict(null), 'NotSet');
  assert.equal(formatResultTimestamp('2026-12-30T10:00:00Z').length > 0, true);
  assert.equal(formatResultTimestamp('not-a-date'), 'not-a-date');
  assert.equal(formatResultTimestamp(''), '--:--:--');
  assert.equal(columnTextAlign({ valueKind: 'Number' }), 'right');
  assert.equal(columnTextAlign({ valueKind: 'Integer' }), 'right');
  assert.equal(columnTextAlign({ valueKind: 'Text' }), 'left');
  // A mixed table can be introduced by a Boolean row before a numeric row.
  // The semantic role keeps numeric columns right-aligned on both sides of
  // the table, including the header rendered before the first result arrives.
  assert.equal(columnTextAlign({ valueKind: 'Boolean', role: 'Value' }), 'right');
  assert.equal(columnTextAlign({ valueKind: 'Text', role: 'LowerLimit' }), 'right');
  assert.equal(columnTextAlign({ valueKind: 'Text', role: 'Name' }), 'left');
  assert.equal(isVerdictColumn({ key: 'verdict', role: 'Verdict' }), true);
  assert.equal(isVerdictColumn({ key: 'v', role: 'value' }), false);
});

test('semantic measurements are the verdict/count source independent of hidden display columns', () => {
  const table = tableSnapshot('r-hidden', {
    display: {
      renderer: 'Measurement',
      // The visible schema hides the value and verdict columns.
      columns: [{ key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' }],
      rows: [{ name: { kind: 'Text', text: 'Voltage' } }]
    }
  });
  const derived = deriveStepResults([table], []);
  assert.equal(derived.length, 1);
  assert.equal(derived[0].key, 'v2:r-hidden:0');
  assert.equal(derived[0].resultName, 'Voltage');
  assert.equal(derived[0].result, '5.01');
  assert.equal(derived[0].verdict, 'Pass');
  assert.equal(derived[0].low, '4.5');
  assert.equal(derived[0].high, '5.5');
  assert.equal(derived[0].unit, 'V');
  assert.equal(derived[0].stepId, 'step-1');
  assert.equal(derived[0].stepRunId, 'run-1');
});

test('deriveStepResults ignores tables without semantic measurements and appends legacy rows', () => {
  const generic = tableSnapshot('r-generic', {
    semanticMeasurements: [],
    display: {
      renderer: 'Table',
      columns: [{ key: 'id', title: 'ID', valueKind: 'Text' }],
      rows: [{ id: { kind: 'Text', text: 'x' } }]
    }
  });
  const measurement = tableSnapshot('r-custom', {
    display: {
      renderer: 'Table',
      columns: [{ key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' }],
      rows: []
    }
  });
  const legacy: ExecutionStepResult = {
    key: 'legacy:1',
    stepId: 'step-1',
    stepRunId: '',
    step: 'Voltage Check',
    resultName: 'LegacyCurrent',
    result: '1.2',
    low: '--',
    high: '--',
    unit: 'A',
    timestamp: '10:00:00',
    duration: '--',
    verdict: 'Fail'
  };
  const derived = deriveStepResults([generic, measurement], [legacy]);
  // Custom table semantic measurements still project, generic (no semantic) does not.
  assert.equal(derived.length, 2);
  assert.equal(derived[0].key, 'v2:r-custom:0');
  assert.equal(derived[1].key, 'legacy:1');
});

test('low and high missing on a semantic measurement become the legacy placeholder', () => {
  const table = tableSnapshot('r-1', {
    semanticMeasurements: [
      { name: 'NoLimit', value: { kind: 'Text', text: 'abc' }, unit: 'V', verdict: 'Fail', sourceRowIndex: 0 }
    ]
  });
  const row = semanticMeasurementToStepResult(table, table.semanticMeasurements![0], 2);
  assert.equal(row.key, 'v2:r-1:2');
  assert.equal(row.low, '--');
  assert.equal(row.high, '--');
  assert.equal(row.result, 'abc');
  assert.equal(row.verdict, 'Fail');
});

test('main schema selection uses the first Measurement renderer and isolates incompatible schemas', () => {
  const mainOld = tableSnapshot('r-main-old');
  const mainNew = tableSnapshot('r-main-new');
  const incompatible = tableSnapshot('r-extra-cols', {
    display: {
      renderer: 'Measurement',
      columns: [
        { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
        { key: 'value', title: 'Value', valueKind: 'Number', role: 'Value' },
        { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' },
        { key: 'temp', title: 'Temperature', valueKind: 'Number', role: 'Reading' }
      ],
      rows: []
    }
  });
  const generic = tableSnapshot('r-generic', {
    display: {
      renderer: 'Table',
      columns: [
        { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
        { key: 'value', title: 'Value', valueKind: 'Number', role: 'Value' },
        { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' }
      ],
      rows: []
    }
  });

  const selection = selectMainResultSchema([mainOld, incompatible, generic, mainNew]);
  assert.deepEqual(selection.columns.map((column) => column.key), ['name', 'value', 'verdict']);
  assert.deepEqual([...selection.mainTableIds].sort(), ['r-main-new', 'r-main-old']);
  assert.notEqual(
    columnsSignature(mainNew.display.columns),
    columnsSignature(incompatible.display.columns)
  );

  const none = selectMainResultSchema([generic]);
  assert.deepEqual(none.columns, []);
  assert.equal(none.mainTableIds.size, 0);
  assert.deepEqual(selectMainResultSchema([]).mainTableIds.size, 0);
});

test('main schema keeps Measurement tables with the same structural schema across mixed value kinds', () => {
  const numeric = tableSnapshot('r-numeric');
  const mixed = tableSnapshot('r-mixed', {
    display: {
      renderer: 'Measurement',
      columns: numeric.display.columns.map((column) => ({
        ...column,
        valueKind: column.role === 'Verdict' || column.role === 'Comment' ? 'Text' : 'Unknown'
      })),
      rows: []
    }
  });
  const selection = selectMainResultSchema([numeric, mixed]);
  assert.deepEqual(selection.columns.map((column) => column.key), numeric.display.columns.map((column) => column.key));
  assert.deepEqual([...selection.mainTableIds].sort(), ['r-mixed', 'r-numeric']);
});

test('legacy measurement projection matches keys and roles and keeps blank limits blank', () => {
  const row = {
    resultName: 'Voltage',
    result: '5.01',
    low: '--',
    high: '5.5',
    unit: 'V',
    verdict: 'Pass' as const
  };
  assert.equal(resultCellText(legacyRowCell(row, { key: 'resultName', role: '' })), 'Voltage');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'something', role: 'Value' })), '5.01');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'lowerLimit', role: 'LowerLimit' })), '');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'upperLimit', role: 'UpperLimit' })), '5.5');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'unit', role: 'Unit' })), 'V');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'verdict', role: 'Verdict' })), 'Pass');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'comment', role: 'Comment' })), '');
  assert.equal(resultCellText(legacyRowCell({ ...row, verdict: 'NotSet' }, { key: 'verdict', role: 'Verdict' }, 'Fail')), 'Fail');
  assert.equal(resultCellText(legacyRowCell(row, { key: 'unknown', role: 'Custom' })), '');
  const genericDisplay = {
    renderer: 'Table' as const,
    columns: [
      { key: 'label', title: 'Label', valueKind: 'Text' as const, role: 'Name' },
      { key: 'reading', title: 'Reading', valueKind: 'Number' as const, role: 'Value' },
      { key: 'status', title: 'Status', valueKind: 'Text' as const, role: 'Verdict' }
    ],
    rows: []
  };
  assert.equal(genericDisplay.columns.length, 3);
});
