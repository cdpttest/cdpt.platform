import type { DutInfoLookupResponse } from './backend';

export type LogLevel = 'Trace' | 'Debug' | 'Information' | 'Warning' | 'Error' | 'Critical';

export interface TapPlanDefinition {
  id: string;
  name: string;
  version: string;
  fileName?: string;
  productCodes?: string[];
  stepCount?: number;
}

export interface ProfileDefinition {
  id: string;
  name: string;
  version: string;
  description?: string;
  operatingMode?: string;
  details?: {
    instruments: { name: string; type: string; settings: Record<string, string> }[];
    dut: { name: string; type: string; settings: Record<string, string> }[];
    resultListeners: string[];
    stepSettings: { step: string; property: string; value: string }[];
  };
}

export interface TestItem {
  stepId: string;
  name: string;
  path: string;
  type: string;
  depth: number;
  isLeaf: boolean;
  status: 'Idle' | 'Running' | 'Pass' | 'Fail' | 'Abort' | 'Inconclusive' | 'NotSet';
  durationMs: number | null;
  latestResult: ExecutionStepResult | null;
  resultCount: number;
}

export interface StartRunInput {
  serialNumber: string;
  productCode: string;
  planId: string;
  profileId: string;
  dutLookup: DutInfoLookupResponse;
}

export interface ExecutionStepRun {
  stepId: string;
  stepRunId: string;
  status: TestItem['status'];
  durationMs: number | null;
  startedAt: string;
  /** Epoch milliseconds used for the live duration while the run is active. */
  startedAtMs: number | null;
}

export interface ExecutionStepResult {
  key: string;
  stepId?: string;
  stepRunId?: string;
  step: string;
  resultName: string;
  low: string;
  high: string;
  unit: string;
  result: string;
  timestamp: string;
  duration: string;
  verdict: 'Pass' | 'Fail' | 'Abort' | 'Inconclusive' | 'NotSet';
}

export type ResultValueKind = 'Null' | 'Number' | 'Integer' | 'Boolean' | 'Text' | 'DateTime' | 'Unknown';

export type ResultRenderer = 'Measurement' | 'Table';

export type ExecutionVerdict = ExecutionStepResult['verdict'];

/** Engine-neutral typed cell. Only the property matching `kind` is populated. */
export interface ResultCell {
  kind: ResultValueKind;
  number?: number | null;
  integerText?: string | null;
  boolean?: boolean | null;
  text?: string | null;
  typeName?: string | null;
}

/** Raw result table column as published by the runner. */
export interface ResultColumn {
  key: string;
  title: string;
  valueKind: ResultValueKind;
  unit?: string;
  role?: string;
  sourceName?: string;
  typeName?: string;
}

/** Ordered display column chosen by the runner's display configuration. */
export interface ResultDisplayColumn {
  key: string;
  title: string;
  valueKind: ResultValueKind;
  unit?: string;
  role?: string;
}

/** Effective Runner display defaults for the compact measurement table. */
export interface ResultDisplayDefaultsDto {
  defaultMode: string;
  columns: ResultDisplayColumn[];
}

export interface ResultSemanticMeasurement {
  name: string;
  value: ResultCell;
  low?: ResultCell | null;
  high?: ResultCell | null;
  unit: string;
  verdict: string;
  comment?: string | null;
  sourceRowIndex: number;
}

export interface ResultTableDisplay {
  renderer: ResultRenderer;
  columns: ResultDisplayColumn[];
  rows: Record<string, ResultCell>[];
}

export interface ResultTableSnapshot {
  schemaVersion: string;
  resultId: string;
  stepRunId: string;
  stepId?: string;
  stepName: string;
  tableName: string;
  timestamp: string;
  sourceColumns: ResultColumn[];
  sourceRows: ResultCell[][];
  semanticMeasurements: ResultSemanticMeasurement[] | null;
  display: ResultTableDisplay;
}

export interface ExecutionLogLine {
  level: LogLevel;
  message: string;
  timestamp: string;
}

export interface RunSummary {
  serialNumber: string;
  productCode: string;
  tapPlanName: string;
  profile: string;
  startTime: string;
  stopTime: string;
  duration: string;
  verdict: 'Pass' | 'Fail' | 'Abort' | 'Inconclusive' | 'Running' | 'Idle';
}

export interface RuntimeSettings {
  showLogs: boolean;
  /** Browser-local Execution preference: keep only the latest cycle of a repeated Step. */
  showLastCycleOnly: boolean;
  logLevel: LogLevel;
  defaultProfileId?: string;
}

export interface ExecutionSettingsOverview {
  currentProfile: string;
  profiles: { name: string; isCurrent: boolean; instrumentCount: number; dutCount: number; connectionCount: number }[];
  components: { typeName: string; displayName: string; groupName: string; isProfile: boolean; isList: boolean }[];
  resultDisplay?: ResultDisplayDefaultsDto | null;
}
