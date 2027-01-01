import type { StartRunRequest } from '../services/cdptApi';
import type { DutContextSnapshot } from '../types/backend';

/**
 * Per-tab, versioned recovery state for Execution Mode.
 *
 * sessionStorage deliberately keeps two browser tabs' sessions and runs
 * isolated. Only identifiers and the user's start intent are stored here;
 * status, results and logs continue to come from the backend.
 */
export const EXECUTION_RUNTIME_STORAGE_KEY = 'cdpt.execution.runtime.v1';
export const EXECUTION_RUNTIME_STORAGE_VERSION = 1 as const;

export interface RunDisplay {
  serialNumber: string;
  productCode: string;
  planId: string;
  planName: string;
  profileId: string;
  profileName: string;
  totalTestCases: number | null;
}

export interface PersistedStartRunRequest extends StartRunRequest {
  idempotencyKey: string;
}

export interface PendingStartIntent {
  request: PersistedStartRunRequest;
  display: RunDisplay;
  selectionReady: boolean;
  /** Read-only lookup snapshot preview captured when the start was requested. */
  snapshot?: DutContextSnapshot;
}

export interface RuntimeRun {
  runId: string;
  sessionId: string;
  startedAt: string;
  display: RunDisplay;
  /** Read-only lookup snapshot preview retained across resume/status when available. */
  snapshot?: DutContextSnapshot;
}

export interface PersistedExecutionState {
  version: typeof EXECUTION_RUNTIME_STORAGE_VERSION;
  sessionId: string;
  /** Per-session secret for the API lifetime lease. Never logged or rendered. */
  ownerToken?: string;
  selectedProfileId: string;
  selectedPlanId: string | null;
  pendingStart: PendingStartIntent | null;
  run: RuntimeRun | null;
}

export interface ExecutionStateStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

function browserStorage(): ExecutionStateStorage | null {
  try {
    return typeof window === 'undefined' ? null : window.sessionStorage;
  } catch {
    return null;
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isString(value: unknown): value is string {
  return typeof value === 'string';
}

function isOptionalString(value: unknown): value is string | undefined {
  return value === undefined || typeof value === 'string';
}

function parseDisplay(value: unknown): RunDisplay | null {
  if (!isRecord(value)) return null;
  const total = value.totalTestCases;
  if (total !== null && total !== undefined && (typeof total !== 'number' || !Number.isFinite(total) || total < 0)) return null;
  if (
    !isString(value.serialNumber) ||
    !isString(value.productCode) ||
    !isString(value.planId) ||
    !isString(value.planName) ||
    !isString(value.profileId) ||
    !isString(value.profileName)
  ) return null;
  return {
    serialNumber: value.serialNumber,
    productCode: value.productCode,
    planId: value.planId,
    planName: value.planName,
    profileId: value.profileId,
    profileName: value.profileName,
    totalTestCases: total ?? null
  };
}

function parseRequest(value: unknown): PersistedStartRunRequest | null {
  if (!isRecord(value)) return null;
  const required = ['dutLookupId', 'logLevel', 'idempotencyKey'];
  if (!required.every(key => isString(value[key]))) return null;
  if (typeof value.showLogs !== 'boolean') return null;
  if (!(value.dutLookupId as string).trim() || !(value.idempotencyKey as string).trim()) return null;
  if (!isOptionalString(value.serialNumber)) return null;
  if (!isOptionalString(value.productCode)) return null;
  return {
    dutLookupId: (value.dutLookupId as string).trim(),
    ...(value.serialNumber !== undefined ? { serialNumber: value.serialNumber } : {}),
    ...(value.productCode !== undefined ? { productCode: value.productCode } : {}),
    showLogs: value.showLogs,
    logLevel: value.logLevel as string,
    idempotencyKey: value.idempotencyKey as string
  };
}

function parseSnapshot(value: unknown): DutContextSnapshot | undefined {
  if (!isRecord(value)) return undefined;
  const required = ['schemaVersion', 'snapshotId', 'serialNumber', 'productCode', 'source', 'retrievedAt'];
  if (!required.every(key => isString(value[key]) && (value[key] as string).trim())) return undefined;
  if ((value.schemaVersion as string).trim() !== '1.0') return undefined;
  if (!isOptionalString(value.upstreamRevision)) return undefined;
  if (!isRecord(value.attributes)) return undefined;
  return {
    schemaVersion: (value.schemaVersion as string).trim(),
    snapshotId: (value.snapshotId as string).trim(),
    serialNumber: (value.serialNumber as string).trim(),
    productCode: (value.productCode as string).trim(),
    source: (value.source as string).trim(),
    upstreamRevision: typeof value.upstreamRevision === 'string' ? value.upstreamRevision : null,
    retrievedAt: value.retrievedAt as string,
    attributes: { ...value.attributes }
  };
}

function parsePending(value: unknown): PendingStartIntent | null {
  if (!isRecord(value) || typeof value.selectionReady !== 'boolean') return null;
  const request = parseRequest(value.request);
  const display = parseDisplay(value.display);
  if (!request || !display) return null;
  const snapshot = value.snapshot === undefined || value.snapshot === null ? undefined : parseSnapshot(value.snapshot);
  if (snapshot && (snapshot.serialNumber !== display.serialNumber || snapshot.productCode !== display.productCode)) return null;
  return { request, display, selectionReady: value.selectionReady, ...(snapshot ? { snapshot } : {}) };
}

function parseRun(value: unknown): RuntimeRun | null {
  if (!isRecord(value)) return null;
  const display = parseDisplay(value.display);
  if (!display || !isString(value.runId) || !value.runId || !isString(value.sessionId) || !value.sessionId || !isString(value.startedAt)) return null;
  const snapshot = value.snapshot === undefined || value.snapshot === null ? undefined : parseSnapshot(value.snapshot);
  if (snapshot && (snapshot.serialNumber !== display.serialNumber || snapshot.productCode !== display.productCode)) return null;
  return { runId: value.runId, sessionId: value.sessionId, startedAt: value.startedAt, display, ...(snapshot ? { snapshot } : {}) };
}

/** Pure parser for persisted JSON; returns null for missing, stale or malformed data. */
export function parseExecutionState(raw: string | null): PersistedExecutionState | null {
  if (!raw) return null;
  let value: unknown;
  try {
    value = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!isRecord(value) || value.version !== EXECUTION_RUNTIME_STORAGE_VERSION) return null;
  if (!isString(value.sessionId) || !isString(value.selectedProfileId)) return null;
  if (!isOptionalString(value.ownerToken)) return null;
  // A session can be persisted before any plan is selected. Keep its owner
  // token and profile recoverable instead of treating the legitimate null as
  // a corrupt record.
  if (value.selectedPlanId !== null && !isOptionalString(value.selectedPlanId)) return null;
  const pending = value.pendingStart === null || value.pendingStart === undefined ? null : parsePending(value.pendingStart);
  if (value.pendingStart !== null && value.pendingStart !== undefined && !pending) return null;
  const run = value.run === null || value.run === undefined ? null : parseRun(value.run);
  if (value.run !== null && value.run !== undefined && !run) return null;
  if (pending && run) return null;
  if (pending && !pending.request.idempotencyKey.trim()) return null;
  if (pending && pending.request.serialNumber !== undefined && pending.request.serialNumber !== pending.display.serialNumber) return null;
  if (pending && pending.request.productCode !== undefined && pending.request.productCode !== pending.display.productCode) return null;
  if (run && run.sessionId !== value.sessionId) return null;
  return {
    version: EXECUTION_RUNTIME_STORAGE_VERSION,
    sessionId: value.sessionId,
    ...(value.ownerToken !== undefined ? { ownerToken: value.ownerToken } : {}),
    selectedProfileId: value.selectedProfileId,
    selectedPlanId: value.selectedPlanId ?? null,
    pendingStart: pending,
    run
  };
}

export function loadExecutionState(storage: ExecutionStateStorage | null = browserStorage()): PersistedExecutionState | null {
  if (!storage) return null;
  try {
    return parseExecutionState(storage.getItem(EXECUTION_RUNTIME_STORAGE_KEY));
  } catch {
    return null;
  }
}

export function saveExecutionState(state: PersistedExecutionState, storage: ExecutionStateStorage | null = browserStorage()): boolean {
  if (!storage) return false;
  try {
    storage.setItem(EXECUTION_RUNTIME_STORAGE_KEY, JSON.stringify(state));
    return true;
  } catch {
    // Quota/privacy-mode failures must not break the live execution session.
    return false;
  }
}

export function clearExecutionState(storage: ExecutionStateStorage | null = browserStorage()): void {
  if (!storage) return;
  try {
    storage.removeItem(EXECUTION_RUNTIME_STORAGE_KEY);
  } catch {
    // Storage is an enhancement, not a requirement for running a test.
  }
}
