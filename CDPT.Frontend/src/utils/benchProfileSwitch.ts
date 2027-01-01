import type { SettingsOverviewDto } from '../types/settings';

export interface BenchProfileSwitchState {
  sessionId: string;
  currentProfile: string;
  targetProfile: string;
  busy: boolean;
  debugActive: boolean;
  hasPlan: boolean;
}

export interface BenchProfileSwitchDeps {
  selectSessionProfile(sessionId: string, profileName: string): Promise<void>;
  selectBenchProfile(profileName: string): Promise<SettingsOverviewDto>;
  getSettingsOverview(): Promise<SettingsOverviewDto>;
}

export interface BenchProfileSwitchResult {
  ok: boolean;
  overview?: SettingsOverviewDto;
  error?: unknown;
  rollbackErrors?: unknown[];
}

export function canSwitchBenchProfile(state: BenchProfileSwitchState): boolean {
  return !state.busy
    && !state.debugActive
    && !state.hasPlan
    && state.sessionId.trim() !== ''
    && state.targetProfile.trim() !== ''
    && state.targetProfile !== state.currentProfile;
}

/**
 * Switch the runner and the single global Bench setting as one user action.
 * The caller must not have an open plan: OpenTAP caches the loaded plan and its cached
 * annotations would otherwise stay bound to the previous profile. If either request fails
 * (including an ambiguous transport failure), restore both values and return the authoritative
 * overview so the page never displays a profile that was not actually selected.
 */
export async function switchBenchProfile(
  state: BenchProfileSwitchState,
  deps: BenchProfileSwitchDeps
): Promise<BenchProfileSwitchResult> {
  if (!canSwitchBenchProfile(state)) return { ok: false };
  const { sessionId, currentProfile, targetProfile } = state;
  let runnerAttempted = false;
  let benchAttempted = false;
  try {
    runnerAttempted = true;
    await deps.selectSessionProfile(sessionId, targetProfile);
    benchAttempted = true;
    const overview = await deps.selectBenchProfile(targetProfile);
    return { ok: true, overview };
  } catch (error) {
    const rollbackErrors: unknown[] = [];
    if (runnerAttempted) {
      try { await deps.selectSessionProfile(sessionId, currentProfile); }
      catch (rollbackError) { rollbackErrors.push(rollbackError); }
    }
    if (benchAttempted) {
      try { await deps.selectBenchProfile(currentProfile); }
      catch (rollbackError) { rollbackErrors.push(rollbackError); }
    }
    let overview: SettingsOverviewDto | undefined;
    try { overview = await deps.getSettingsOverview(); }
    catch (overviewError) { rollbackErrors.push(overviewError); }
    return { ok: false, error, rollbackErrors, overview };
  }
}
