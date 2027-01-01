/**
 * Formats a measured step duration using the Execution UI convention:
 * - below 1 s: integer milliseconds
 * - 1 s and above: whole seconds
 */
export function formatDurationMs(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '';
  const duration = Math.max(0, value);
  // Pick the unit from the measured value, not from its rounded display value:
  // 999.6 ms is still a sub-second step and must not be promoted to "1 s".
  if (duration < 1000) return `${Math.round(duration)} ms`;
  return `${Math.floor(duration / 1000)} s`;
}

/** Formats the plan-level duration as whole seconds only. */
export function formatPlanDurationMs(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '0 s';
  return `${Math.floor(Math.max(0, value) / 1000)} s`;
}
