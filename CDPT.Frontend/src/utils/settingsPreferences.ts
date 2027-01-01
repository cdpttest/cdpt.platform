import type { RuntimeSettings } from '@/types/execution';

const LOG_LEVELS: RuntimeSettings['logLevel'][] = ['Trace', 'Debug', 'Information', 'Warning', 'Error', 'Critical'];

export function defaultRuntimeSettings(): RuntimeSettings {
  return {
    showLogs: true,
    showLastCycleOnly: false,
    logLevel: 'Information',
    defaultProfileId: undefined
  };
}

/**
 * Normalizes persisted browser preferences. Version 2 briefly stored a repeat-display
 * preference as `lastCycleResult`; read it once when the neutral name is absent so an
 * upgrade keeps the operator's choice. Unknown or removed fields are not carried forward.
 */
export function normalizeRuntimeSettings(value: unknown): RuntimeSettings {
  const defaults = defaultRuntimeSettings();
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return defaults;
  const parsed = value as Record<string, unknown>;
  const showLastCycleOnly = typeof parsed.showLastCycleOnly === 'boolean'
    ? parsed.showLastCycleOnly
    : parsed.lastCycleResult === true;
  return {
    showLogs: parsed.showLogs !== false,
    showLastCycleOnly,
    logLevel: LOG_LEVELS.includes(parsed.logLevel as RuntimeSettings['logLevel'])
      ? parsed.logLevel as RuntimeSettings['logLevel']
      : defaults.logLevel,
    defaultProfileId: typeof parsed.defaultProfileId === 'string' ? parsed.defaultProfileId : undefined
  };
}
