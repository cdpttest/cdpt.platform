import type {
  ExecutionStepResult,
  ExecutionVerdict,
  ResultCell,
  ResultColumn,
  ResultDisplayColumn,
  ResultRenderer,
  ResultSemanticMeasurement,
  ResultTableDisplay,
  ResultTableSnapshot,
  ResultValueKind,
} from '@/types/execution';

/**
 * Pure helpers that turn the engine-neutral result table contract into display
 * data. Nothing here knows about OpenTAP or any specific test engine: only the
 * generic value kinds, column keys and semantic roles defined by the contract
 * are used.
 */

const VALUE_KINDS: readonly ResultValueKind[] = [
  'Null',
  'Number',
  'Integer',
  'Boolean',
  'Text',
  'DateTime',
  'Unknown',
];

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function asArray(value: unknown): unknown[] {
  return Array.isArray(value) ? value : [];
}

function asString(value: unknown, fallback = ''): string {
  if (typeof value === 'string') return value;
  if (typeof value === 'number' && Number.isFinite(value)) return String(value);
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  return fallback;
}

function optionalString(value: unknown): string | undefined {
  if (typeof value === 'string') return value;
  if (typeof value === 'number' && Number.isFinite(value)) return String(value);
  return undefined;
}

export function normalizeValueKind(raw: unknown): ResultValueKind {
  if (typeof raw !== 'string') return 'Unknown';
  const needle = raw.trim().toLowerCase();
  return VALUE_KINDS.find((kind) => kind.toLowerCase() === needle) ?? 'Unknown';
}

export function nullCell(): ResultCell {
  return { kind: 'Null' };
}

export function textCell(text: string): ResultCell {
  return { kind: 'Text', text };
}

/**
 * Tolerantly parse one cell. Unknown kinds never throw and never drop the
 * table: they degrade to a text/placeholder cell.
 */
export function parseResultCell(raw: unknown): ResultCell {
  if (raw === null || raw === undefined) return nullCell();
  if (typeof raw === 'string') return textCell(raw);
  if (typeof raw === 'number') {
    return Number.isFinite(raw) ? { kind: 'Number', number: raw } : textCell(String(raw));
  }
  if (typeof raw === 'boolean') return { kind: 'Boolean', boolean: raw };
  if (!isRecord(raw)) return nullCell();

  const typeName = optionalString(raw.typeName);
  const kind = normalizeValueKind(raw.kind);

  switch (kind) {
    case 'Null':
      return { kind: 'Null' };
    case 'Number': {
      const number = typeof raw.number === 'number' && Number.isFinite(raw.number) ? raw.number : null;
      if (number === null) {
        const fallback = optionalString(raw.text) ?? optionalString(raw.integerText);
        return fallback !== undefined ? { kind: 'Unknown', text: fallback, typeName } : nullCell();
      }
      return { kind: 'Number', number };
    }
    case 'Integer': {
      const integerText =
        typeof raw.integerText === 'string'
          ? raw.integerText
          : typeof raw.number === 'number' && Number.isFinite(raw.number)
            ? String(raw.number)
            : undefined;
      if (integerText === undefined) return nullCell();
      return { kind: 'Integer', integerText };
    }
    case 'Boolean': {
      if (typeof raw.boolean !== 'boolean') {
        const fallback = optionalString(raw.text);
        return fallback !== undefined ? { kind: 'Unknown', text: fallback, typeName } : nullCell();
      }
      return { kind: 'Boolean', boolean: raw.boolean };
    }
    case 'Text':
    case 'DateTime': {
      const text = raw.text;
      if (typeof text === 'string') return { kind, text };
      const fallback = optionalString(text);
      if (fallback !== undefined) return { kind, text: fallback };
      return { kind: 'Null' };
    }
    default: {
      const text =
        optionalString(raw.text) ??
        optionalString(raw.integerText) ??
        (typeof raw.number === 'number' && Number.isFinite(raw.number) ? String(raw.number) : undefined) ??
        (typeof raw.boolean === 'boolean' ? String(raw.boolean) : undefined) ??
        '';
      return { kind: 'Unknown', text, typeName };
    }
  }
}

export function parseResultColumn(raw: unknown): ResultColumn | null {
  if (!isRecord(raw)) return null;
  const key = optionalString(raw.key)?.trim();
  if (!key) return null;
  const title = optionalString(raw.title)?.trim() || key;
  const column: ResultColumn = {
    key,
    title,
    valueKind: normalizeValueKind(raw.valueKind),
  };
  const unit = optionalString(raw.unit);
  const role = optionalString(raw.role);
  const sourceName = optionalString(raw.sourceName);
  const typeName = optionalString(raw.typeName);
  if (unit !== undefined) column.unit = unit;
  if (role !== undefined) column.role = role;
  if (sourceName !== undefined) column.sourceName = sourceName;
  if (typeName !== undefined) column.typeName = typeName;
  return column;
}

export function parseDisplayColumn(raw: unknown): ResultDisplayColumn | null {
  if (!isRecord(raw)) return null;
  const key = optionalString(raw.key)?.trim();
  if (!key) return null;
  const column: ResultDisplayColumn = {
    key,
    title: optionalString(raw.title)?.trim() || key,
    valueKind: normalizeValueKind(raw.valueKind),
  };
  const unit = optionalString(raw.unit);
  const role = optionalString(raw.role);
  if (unit !== undefined) column.unit = unit;
  if (role !== undefined) column.role = role;
  return column;
}

export function parseSemanticMeasurement(raw: unknown): ResultSemanticMeasurement | null {
  if (!isRecord(raw)) return null;
  const name = optionalString(raw.name)?.trim() ?? '';
  const value = parseResultCell(raw.value);
  const measurement: ResultSemanticMeasurement = {
    name,
    value,
    unit: optionalString(raw.unit) ?? '',
    verdict: optionalString(raw.verdict) ?? '',
    sourceRowIndex:
      typeof raw.sourceRowIndex === 'number' && Number.isFinite(raw.sourceRowIndex)
        ? Math.trunc(raw.sourceRowIndex)
        : -1,
  };
  if (raw.low !== undefined && raw.low !== null) measurement.low = parseResultCell(raw.low);
  if (raw.high !== undefined && raw.high !== null) measurement.high = parseResultCell(raw.high);
  const comment = raw.comment;
  if (typeof comment === 'string') measurement.comment = comment;
  return measurement;
}

/** Generic fallback projection used only when the backend did not send display data. */
export function synthesizeMeasurementDisplay(
  measurements: readonly ResultSemanticMeasurement[],
): ResultTableDisplay {
  const columns: ResultDisplayColumn[] = [
    { key: 'name', title: 'Name', valueKind: 'Text', role: 'Name' },
    { key: 'value', title: 'Value', valueKind: 'Text', role: 'Value' },
    { key: 'low', title: 'Low', valueKind: 'Text', role: 'LowerLimit' },
    { key: 'high', title: 'High', valueKind: 'Text', role: 'UpperLimit' },
    { key: 'unit', title: 'Unit', valueKind: 'Text', role: 'Unit' },
    { key: 'verdict', title: 'Verdict', valueKind: 'Text', role: 'Verdict' },
    { key: 'comment', title: 'Comment', valueKind: 'Text', role: 'Comment' },
  ];
  const rows: Record<string, ResultCell>[] = measurements.map((measurement) => ({
    name: textCell(measurement.name),
    value: measurement.value,
    low: measurement.low ?? nullCell(),
    high: measurement.high ?? nullCell(),
    unit: textCell(measurement.unit),
    verdict: textCell(measurement.verdict),
    comment: textCell(measurement.comment ?? ''),
  }));
  return { renderer: 'Measurement', columns, rows };
}

function normalizeDisplayRows(
  rawRows: unknown,
  columns: readonly ResultDisplayColumn[],
): Record<string, ResultCell>[] {
  if (!Array.isArray(rawRows)) return [];
  return rawRows.filter(isRecord).map((rawRow) => {
    const row: Record<string, ResultCell> = {};
    for (const column of columns) {
      row[column.key] = parseResultCell(rawRow[column.key]);
    }
    return row;
  });
}

/**
 * Parse a result event payload into a normalized v2 table snapshot, or return
 * null when this is not a v2 payload (legacy rows are handled separately).
 * Validation is deliberately structural only: schemaVersion, resultId, array
 * shapes, column keys and cell kinds. A malformed optional field degrades to a
 * safe fallback instead of throwing or discarding the table.
 */
export function parseResultTableSnapshotPayload(payload: unknown): ResultTableSnapshot | null {
  if (!isRecord(payload)) return null;
  const version = asString(payload.schemaVersion).trim();
  if (version !== '2.0' && version !== '2') return null;
  const resultId = asString(payload.resultId).trim();
  if (!resultId) return null;

  const sourceColumns = asArray(payload.sourceColumns)
    .map(parseResultColumn)
    .filter((column): column is ResultColumn => column !== null);
  const sourceRows: ResultCell[][] = asArray(payload.sourceRows)
    .filter(Array.isArray)
    .map((row) => (row as unknown[]).map(parseResultCell));
  const semanticMeasurements: ResultSemanticMeasurement[] | null = Array.isArray(
    payload.semanticMeasurements,
  )
    ? payload.semanticMeasurements
        .map(parseSemanticMeasurement)
        .filter((measurement): measurement is ResultSemanticMeasurement => measurement !== null)
    : null;

  const displayRaw = isRecord(payload.display) ? payload.display : null;
  const rawRenderer = displayRaw?.renderer;
  let renderer: ResultRenderer =
    rawRenderer === 'Measurement' || rawRenderer === 'Table' ? rawRenderer : 'Table';
  let columns = asArray(displayRaw?.columns)
    .map(parseDisplayColumn)
    .filter((column): column is ResultDisplayColumn => column !== null);
  let rows = normalizeDisplayRows(displayRaw?.rows, columns);

  if (columns.length === 0) {
    if (semanticMeasurements && semanticMeasurements.length > 0) {
      const synthesized = synthesizeMeasurementDisplay(semanticMeasurements);
      renderer = 'Measurement';
      columns = synthesized.columns;
      rows = synthesized.rows;
    } else if (sourceColumns.length > 0) {
      columns = sourceColumns.map((column) => ({
        key: column.key,
        title: column.title,
        valueKind: column.valueKind,
        ...(column.unit !== undefined ? { unit: column.unit } : {}),
        ...(column.role !== undefined ? { role: column.role } : {}),
      }));
      rows = sourceRows.map((cells) => {
        const row: Record<string, ResultCell> = {};
        columns.forEach((column, index) => {
          row[column.key] = cells[index] ?? nullCell();
        });
        return row;
      });
    }
  } else if (!Array.isArray(displayRaw?.rows) && sourceColumns.length === columns.length) {
    // Display columns are present but rows were omitted: project source rows by position.
    rows = sourceRows.map((cells) => {
      const row: Record<string, ResultCell> = {};
      columns.forEach((column, index) => {
        row[column.key] = cells[index] ?? nullCell();
      });
      return row;
    });
  }

  return {
    schemaVersion: version === '2' ? '2.0' : version,
    resultId,
    stepRunId: asString(payload.stepRunId),
    ...(optionalString(payload.stepId) ? { stepId: asString(payload.stepId) } : {}),
    stepName: asString(payload.stepName),
    tableName: asString(payload.tableName),
    timestamp: asString(payload.timestamp),
    sourceColumns,
    sourceRows,
    semanticMeasurements,
    display: { renderer, columns, rows },
  };
}

export function extractLegacyRows(payload: unknown): Record<string, unknown>[] {
  if (!isRecord(payload)) return [];
  if (Array.isArray(payload.rows)) return payload.rows.filter(isRecord);
  return [payload];
}

export type ParsedResultPayload =
  | { kind: 'v2'; table: ResultTableSnapshot }
  | { kind: 'legacy'; rows: Record<string, unknown>[] }
  | { kind: 'empty' };

/** Prefer v2 when parsing succeeds; legacy rows are only a fallback. */
export function parseResultEventPayload(payload: unknown): ParsedResultPayload {
  const table = parseResultTableSnapshotPayload(payload);
  if (table) return { kind: 'v2', table };
  const rows = extractLegacyRows(payload);
  return rows.length > 0 ? { kind: 'legacy', rows } : { kind: 'empty' };
}

export function parseExecutionVerdict(value: unknown): ExecutionVerdict {
  if (typeof value !== 'string') return 'NotSet';
  switch (value.trim().toLowerCase()) {
    case 'pass':
    case 'passed':
      return 'Pass';
    case 'fail':
    case 'failed':
      return 'Fail';
    case 'abort':
    case 'aborted':
    case 'error':
    case 'terminated':
      return 'Abort';
    case 'inconclusive':
      return 'Inconclusive';
    default:
      return 'NotSet';
  }
}

/**
 * Format a numeric cell like the legacy OpenTAP text projection without
 * grouping or scientific notation. Fifteen significant digits mirror the
 * default .NET numeric precision of the former runner-side display text.
 */
export function formatResultNumber(value: number): string {
  if (!Number.isFinite(value)) return '';
  const rounded = Number(value.toPrecision(15));
  return new Intl.NumberFormat('en-US', {
    useGrouping: false,
    maximumFractionDigits: 28
  }).format(rounded);
}

/** Display text of a typed cell. Null renders as the provided placeholder. */
export function resultCellText(cell: ResultCell | undefined | null, fallback = '—'): string {
  if (!cell) return fallback;
  switch (cell.kind) {
    case 'Null':
      return fallback;
    case 'Number':
      return typeof cell.number === 'number' && Number.isFinite(cell.number)
        ? formatResultNumber(cell.number)
        : (cell.text ?? fallback);
    case 'Integer':
      return cell.integerText ?? (typeof cell.number === 'number' && Number.isFinite(cell.number) ? formatResultNumber(cell.number) : fallback);
    case 'Boolean':
      return typeof cell.boolean === 'boolean' ? (cell.boolean ? 'True' : 'False') : fallback;
    case 'Text':
      return cell.text ?? '';
    case 'DateTime':
      return cell.text ?? fallback;
    case 'Unknown':
      return cell.text && cell.text.length > 0 ? cell.text : fallback;
    default:
      return fallback;
  }
}

export function formatResultTimestamp(raw: string | undefined | null): string {
  if (!raw) return '--:--:--';
  const date = new Date(raw);
  if (Number.isNaN(date.getTime())) return raw;
  return date.toLocaleTimeString('en-US', { hour12: false });
}

export function isVerdictColumn(column: Pick<ResultDisplayColumn, 'role' | 'key'>): boolean {
  const role = (column.role ?? '').trim().toLowerCase();
  return role === 'verdict';
}

export function columnTextAlign(column: { valueKind: string; role?: string | null }): 'left' | 'right' {
  const role = (column.role ?? '').trim().toLowerCase();
  if (role === 'value' || role === 'lowerlimit' || role === 'upperlimit') return 'right';
  return column.valueKind === 'Number' || column.valueKind === 'Integer' ? 'right' : 'left';
}

/**
 * Convert one semantic measurement into the legacy-shaped measurement row used
 * by verdict projection and summaries. The value always comes from the
 * semantic measurement, never from a display column that may hide it.
 */
export function semanticMeasurementToStepResult(
  table: ResultTableSnapshot,
  measurement: ResultSemanticMeasurement,
  index: number,
): ExecutionStepResult {
  const stepName = table.stepName || 'Test step';
  const resultName = measurement.name || table.tableName || 'Result';
  return {
    key: `v2:${table.resultId}:${index}`,
    ...(table.stepId ? { stepId: table.stepId } : {}),
    stepRunId: table.stepRunId,
    step: stepName,
    resultName,
    low: resultCellText(measurement.low, '--'),
    high: resultCellText(measurement.high, '--'),
    unit: measurement.unit ?? '',
    result: resultCellText(measurement.value, '--'),
    timestamp: formatResultTimestamp(table.timestamp),
    duration: '--',
    verdict: parseExecutionVerdict(measurement.verdict),
  };
}

/**
 * Derived measurement selector: semantic measurements from retained result
 * tables plus legacy rows for producers that only emit the legacy contract.
 * Custom (Table renderer) tables without semantic measurements do not produce
 * measurement rows and do not affect verdicts/counts.
 */
export function deriveStepResults(
  tables: readonly ResultTableSnapshot[],
  legacyResults: readonly ExecutionStepResult[],
): ExecutionStepResult[] {
  const rows: ExecutionStepResult[] = [];
  for (const table of tables) {
    const measurements = table.semanticMeasurements ?? [];
    measurements.forEach((measurement, index) => {
      rows.push(semanticMeasurementToStepResult(table, measurement, index));
    });
  }
  for (const legacy of legacyResults) rows.push(legacy);
  return rows;
}

export function columnsSignature(columns: readonly ResultDisplayColumn[]): string {
  return columns
    .map((column) =>
      // A backend selection config is schema-based, not cell-type-based. One
      // result table can carry mixed value kinds (for example numeric values
      // and booleans in the same column), so aligning the compact view must
      // not split otherwise identical standard measurement tables by kind.
      [column.key, column.title, column.unit ?? '', column.role ?? ''].join('\u001f'),
    )
    .join('\u001e');
}

export interface MainResultSchemaSelection {
  columns: ResultDisplayColumn[];
  /** Result ids rendered in the compact primary measurement table. */
  mainTableIds: Set<string>;
}

/**
 * Pick the backend-selected schema of the first Measurement-renderer table.
 * The first table normally supplies the concrete numeric column alignment;
 * later tables with the same structural schema are rendered with their own
 * typed cells.
 * Only Measurement tables sharing that exact schema render in the primary
 * compact table; everything else (Table renderer, incompatible schemas) goes
 * to expandable per-table generic views.
 */
export function selectMainResultSchema(
  tables: readonly ResultTableSnapshot[],
): MainResultSchemaSelection {
  let chosen: ResultTableSnapshot | null = null;
  for (let index = 0; index < tables.length; index += 1) {
    const table = tables[index];
    if (table.display.renderer === 'Measurement' && table.display.columns.length > 0) {
      chosen = table;
      break;
    }
  }
  if (!chosen) return { columns: [], mainTableIds: new Set() };
  const signature = columnsSignature(chosen.display.columns);
  const mainTableIds = new Set<string>();
  for (const table of tables) {
    if (
      table.display.renderer === 'Measurement' &&
      columnsSignature(table.display.columns) === signature
    ) {
      mainTableIds.add(table.resultId);
    }
  }
  return { columns: chosen.display.columns.map((column) => ({ ...column })), mainTableIds };
}

type LegacyField = 'resultName' | 'result' | 'low' | 'high' | 'unit' | 'verdict' | 'comment';

const LEGACY_ROLE_FIELDS: Record<string, LegacyField> = {
  name: 'resultName',
  value: 'result',
  lowerlimit: 'low',
  low: 'low',
  upperlimit: 'high',
  high: 'high',
  unit: 'unit',
  verdict: 'verdict',
  comment: 'comment',
};

const LEGACY_KEY_FIELDS: Record<string, LegacyField> = {
  resultname: 'resultName',
  name: 'resultName',
  result: 'result',
  value: 'result',
  low: 'low',
  lowerlimit: 'low',
  high: 'high',
  upperlimit: 'high',
  unit: 'unit',
  verdict: 'verdict',
  comment: 'comment',
};

/**
 * Project a legacy (or semantic-derived) measurement row onto a generic
 * display column, matching by column key first and semantic role second.
 * Legacy strings become text cells so legacy rendering stays byte-identical
 * for existing views; empty legacy limits stay blank.
 */
export function legacyRowCell(
  row: Pick<ExecutionStepResult, 'resultName' | 'result' | 'low' | 'high' | 'unit' | 'verdict'>,
  column: Pick<ResultDisplayColumn, 'key' | 'role'>,
  fallbackVerdict = '',
): ResultCell {
  const keyField = LEGACY_KEY_FIELDS[column.key.trim().toLowerCase()];
  const roleField = LEGACY_ROLE_FIELDS[(column.role ?? '').trim().toLowerCase()];
  const field = keyField ?? roleField;
  if (!field) return textCell('');
  if (field === 'comment') return textCell('');
  if (field === 'verdict') {
    const verdict = row.verdict === 'NotSet' ? fallbackVerdict : row.verdict;
    return textCell(verdict ?? '');
  }
  if (field === 'low' || field === 'high') {
    const raw = row[field];
    return textCell(raw && raw !== '--' ? raw : '');
  }
  return textCell(row[field] ?? '');
}

export { isRecord as isPlainRecord };
