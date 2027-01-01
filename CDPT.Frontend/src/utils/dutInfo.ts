import type { DutContextSnapshot, DutInfoLookupResponse } from '../types/backend';
import type { StartRunRequest } from '../services/cdptApi';

/** Schema version this frontend knows how to render. Unknown versions are rejected, never guessed. */
export const SUPPORTED_DUT_SCHEMA_VERSION = '1.0';

export interface DutIdentityExpectation {
  serialNumber: string;
  productCode: string;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function requireNonEmptyString(record: Record<string, unknown>, field: string, context: string): string {
  const value = record[field];
  if (typeof value !== 'string' || !value.trim()) {
    throw new Error(`Invalid DUT information response: ${context}.${field} must be a non-empty string.`);
  }
  return value;
}

function requireTimestamp(record: Record<string, unknown>, field: string, context: string): string {
  const value = requireNonEmptyString(record, field, context);
  if (Number.isNaN(Date.parse(value))) {
    throw new Error(`Invalid DUT information response: ${context}.${field} must be a timestamp.`);
  }
  return value.trim();
}

function parseAttributes(value: unknown): Record<string, unknown> {
  if (value === undefined || value === null) return {};
  if (!isRecord(value)) {
    throw new Error('Invalid DUT information response: snapshot.attributes must be an object.');
  }
  return { ...value };
}

function assertIdentityMatches(snapshot: DutContextSnapshot, expected?: DutIdentityExpectation): void {
  if (!expected) return;
  if (snapshot.serialNumber.trim() !== expected.serialNumber.trim()
    || snapshot.productCode.trim() !== expected.productCode.trim()) {
    throw new Error('Invalid DUT information response: snapshot identity does not match the requested serial number and product code.');
  }
}

/**
 * Validate and normalize the immutable snapshot returned by the lookup endpoint.
 * Attribute values are intentionally kept as-is (string, number, boolean, array, object)
 * so the preview can render them generically without knowing product-specific fields.
 */
export function parseDutContextSnapshot(value: unknown, expected?: DutIdentityExpectation): DutContextSnapshot {
  if (!isRecord(value)) {
    throw new Error('Invalid DUT information response: snapshot must be an object.');
  }
  const schemaVersion = requireNonEmptyString(value, 'schemaVersion', 'snapshot').trim();
  if (schemaVersion !== SUPPORTED_DUT_SCHEMA_VERSION) {
    throw new Error(`Unsupported DUT information schema version: ${schemaVersion}`);
  }
  const snapshotId = requireNonEmptyString(value, 'snapshotId', 'snapshot').trim();
  const serialNumber = requireNonEmptyString(value, 'serialNumber', 'snapshot').trim();
  const productCode = requireNonEmptyString(value, 'productCode', 'snapshot').trim();
  const source = requireNonEmptyString(value, 'source', 'snapshot').trim();
  const retrievedAt = requireTimestamp(value, 'retrievedAt', 'snapshot');
  const rawRevision = value.upstreamRevision;
  let upstreamRevision: string | null;
  if (rawRevision === undefined || rawRevision === null) {
    upstreamRevision = null;
  } else if (typeof rawRevision === 'string') {
    upstreamRevision = rawRevision.trim() || null;
  } else {
    throw new Error('Invalid DUT information response: snapshot.upstreamRevision must be a string or null.');
  }
  const snapshot: DutContextSnapshot = {
    schemaVersion,
    snapshotId,
    serialNumber,
    productCode,
    source,
    upstreamRevision,
    retrievedAt,
    attributes: parseAttributes(value.attributes)
  };
  assertIdentityMatches(snapshot, expected);
  return snapshot;
}

export function parseDutInfoLookupResponse(value: unknown, expected?: DutIdentityExpectation): DutInfoLookupResponse {
  if (!isRecord(value)) {
    throw new Error('Invalid DUT information response: body must be an object.');
  }
  const lookupId = requireNonEmptyString(value, 'lookupId', 'lookup').trim();
  const expiresAt = requireTimestamp(value, 'expiresAt', 'lookup');
  const snapshot = parseDutContextSnapshot(value.snapshot, expected);
  return { lookupId, expiresAt, snapshot };
}

/** Render a snapshot attribute value for the generic read-only preview. */
export function formatDutAttribute(value: unknown): string {
  if (value === null || value === undefined) return 'null';
  if (typeof value === 'string') return value;
  if (typeof value === 'number' || typeof value === 'boolean') return String(value);
  try {
    const serialized = JSON.stringify(value);
    return serialized === undefined ? String(value) : serialized;
  } catch {
    return String(value);
  }
}

/**
 * Build the StartRunRequest from the confirmed lookup.
 * The identity is the backend-issued lookupId; serialNumber/productCode are only an echo
 * of the looked-up snapshot. Legacy fields (lotNo, comment, ...) are never sent.
 */
export function buildStartRunPayload(
  lookup: DutInfoLookupResponse,
  settings: { showLogs: boolean; logLevel: string },
  idempotencyKey: string
): StartRunRequest & { idempotencyKey: string } {
  const lookupId = typeof lookup?.lookupId === 'string' ? lookup.lookupId.trim() : '';
  if (!lookupId) {
    throw new Error('DUT information lookup is required before starting a test.');
  }
  if (!lookup.snapshot) {
    throw new Error('DUT information lookup is required before starting a test.');
  }
  const key = typeof idempotencyKey === 'string' ? idempotencyKey.trim() : '';
  if (!key) {
    throw new Error('An idempotency key is required before starting a test.');
  }
  return {
    dutLookupId: lookupId,
    serialNumber: lookup.snapshot.serialNumber.trim(),
    productCode: lookup.snapshot.productCode.trim(),
    showLogs: settings.showLogs,
    logLevel: settings.logLevel,
    idempotencyKey: key
  };
}
