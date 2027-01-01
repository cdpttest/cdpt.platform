import { computed, ref } from 'vue';
import { defineStore } from 'pinia';
import { appConfig } from '@/config';
import { createExecutionApiClient } from '@/services/cdptApi';
import {
  ExecutionApiError,
  isRemoteAuthenticationFailure,
  isRemoteAuthorizationFailure,
  isTransientExecutionError,
  isUnrecoverableExecutionSession
} from '@/services/executionErrors';
import { createExecutionLease } from '@/services/executionLease';
import { acquireExecutionOwnership, releaseExecutionOwnership } from '@/services/executionOwnership';
import { createExecutionRealtime } from '@/services/executionRealtime';
import {
  clearExecutionAccess,
  getExecutionAccessToken,
  restoreExecutionAccess,
  setExecutionUnauthorizedHandler,
  setLocalExecutionAccessToken,
  storeExecutionAccess
} from '@/services/executionAuth';
import { useSettingsStore } from '@/stores/settings';
import { clearErrorNotifications } from '@/notifications';
import { formatPlanDurationMs } from '@/utils/duration';
import { projectFinishedRun, type FinalRunVerdict } from '@/utils/executionRunProjection';
import { resolveExecutionStartupPhase } from '@/utils/executionStartup';
import { buildStartRunPayload, parseDutInfoLookupResponse } from '@/utils/dutInfo';
import {
  applyLegacyResult,
  applyResultSnapshot,
  createResultLedgerState,
  isStepRunRetired,
  registerActiveStepRun,
  resetResultLedger,
  retireStepRunsInSteps,
  type LedgerApplyOutcome,
  type ResultLedgerState
} from '@/utils/executionResultLedger';
import {
  deriveStepResults,
  parseExecutionVerdict as parseVerdict,
  parseResultEventPayload
} from '@/utils/executionResultPresentation';
import {
  clearExecutionState,
  loadExecutionState,
  saveExecutionState,
  type PendingStartIntent,
  type PersistedStartRunRequest,
  type RunDisplay,
  type RuntimeRun
} from '@/utils/executionPersistence';
import type {
  DutContextSnapshot,
  DutInfoLookupResponse,
  ExecutionEventBatch,
  ExecutionEventEnvelope,
  ExecutionLifecycleState,
  PlanSummaryResponse,
  ProfileSummaryResponse,
  RunSnapshotResponse,
  RunStatusResponse
} from '@/types/backend';
import type {
  ExecutionLogLine,
  ExecutionStepResult,
  ExecutionStepRun,
  LogLevel,
  ProfileDefinition,
  ResultDisplayDefaultsDto,
  ResultTableSnapshot,
  RunSummary,
  StartRunInput,
  TapPlanDefinition,
  TestItem
} from '@/types/execution';

const api = createExecutionApiClient();

function isTerminal(state: ExecutionLifecycleState) {
  return state === 'Completed' || state === 'Failed' || state === 'Terminated';
}

function parseLevel(value: unknown): LogLevel {
  const key = String(value ?? '').toLowerCase();
  if (key === 'trace') return 'Trace';
  if (key === 'debug') return 'Debug';
  if (key === 'warning' || key === 'warn') return 'Warning';
  if (key === 'error') return 'Error';
  if (key === 'critical') return 'Critical';
  return 'Information';
}

function levelValue(level: LogLevel) {
  return ['Trace', 'Debug', 'Information', 'Warning', 'Error', 'Critical'].indexOf(level);
}

function localTime(value: unknown) {
  const date = new Date(String(value ?? ''));
  return Number.isNaN(date.getTime()) ? '--:--:--' : date.toLocaleTimeString('en-US', { hour12: false });
}

function epochMs(value: unknown): number | null {
  const parsed = Date.parse(String(value ?? ''));
  return Number.isNaN(parsed) ? null : parsed;
}

function numberOrNull(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

function text(value: unknown, fallback = '--') {
  if (value === null || value === undefined || value === '') return fallback;
  return String(value);
}

export const useExecutionStore = defineStore('execution', () => {
  const settingsStore = useSettingsStore();

  const backendConnection = ref<'unchecked' | 'checking' | 'connected' | 'disconnected'>('unchecked');
  const connectionError = ref('');
  const connectionAttempts = ref(0);
  const connectionState = ref<'connected' | 'disconnected' | 'reconnecting'>('disconnected');
  const accessMode = ref<'unknown' | 'LocalTrusted' | 'RemoteAuthenticated'>('unknown');
  const authenticated = ref(false);
  const authUsername = ref('');
  const authPassword = ref('');
  const authError = ref('');
  const authBusy = ref(false);

  const sessionId = ref('');
  // Kept out of the rendered UI/logs; only sessionStorage needs this secret.
  const ownerToken = ref('');
  const profiles = ref<ProfileDefinition[]>([]);
  const plans = ref<TapPlanDefinition[]>([]);
  const selectedProfileId = ref('');
  const selectedPlanId = ref('');
  const pendingStart = ref<PendingStartIntent | null>(null);
  const runtimeRun = ref<RuntimeRun | null>(null);
  /** Read-only lookup snapshot preview; retained while a pending start or run references it. */
  const dutSnapshot = ref<DutContextSnapshot | null>(null);
  const restoring = ref(false);

  const runState = ref<ExecutionLifecycleState>('Ready');
  const currentRunId = ref('');
  const running = ref(false);
  const busy = ref(false);
  const lastError = ref('');
  const startupError = ref('');
  const summary = ref<RunSummary | null>(null);
  const testItems = ref<TestItem[]>([]);
  const stepRuns = ref<ExecutionStepRun[]>([]);
  /** Additive v2 result tables, keyed by stable resultId in the ledger. */
  const resultTables = ref<ResultTableSnapshot[]>([]);
  /** Runner-configured headings for the compact measurement table before a run exists. */
  const defaultResultDisplay = ref<ResultDisplayDefaultsDto | null>(null);
  /** Legacy measurement rows, used only when a result event had no v2 snapshot. */
  const legacyResultRows = ref<ExecutionStepResult[]>([]);
  /** Derived measurement projection: semantic measurements from v2 tables + legacy rows. */
  const stepResults = computed<ExecutionStepResult[]>(() =>
    deriveStepResults(resultTables.value, legacyResultRows.value)
  );
  const logs = ref<ExecutionLogLine[]>([]);
  const completedTestCases = ref(0);
  const totalTestCases = ref<number | null>(null);
  const currentStepId = ref('');
  const lastSequence = ref(0);
  const lastControlSequence = ref(0);
  const lastResultSequence = ref(0);
  const elapsedSeconds = ref(0);
  const startedAt = ref('');
  const endedAt = ref('');
  const authoritativeRunDurationMs = ref<number | null>(null);
  const finalVerdict = ref<'Pass' | 'Fail' | 'Abort' | 'Inconclusive' | undefined>();

  const locked = computed(() => running.value || busy.value || restoring.value || pendingStart.value !== null);
  const testProgressPercent = computed(() => totalTestCases.value === null || totalTestCases.value <= 0
    ? 0
    : Math.min(100, completedTestCases.value / totalTestCases.value * 100));
  const currentProfile = computed(() => profiles.value.find((profile) => profile.id === selectedProfileId.value));
  const activeStep = computed(() => testItems.value.find((item) => item.status === 'Running') ?? null);
  const filteredLogs = computed(() => logs.value.filter((line) => levelValue(line.level) >= levelValue(settingsStore.settings.logLevel)));
  const startupStatus = computed(() => resolveExecutionStartupPhase({
    pending: pendingStart.value !== null,
    hasRun: currentRunId.value !== '',
    error: startupError.value
  }));
  const stateLabel = computed(() => {
    if (startupStatus.value !== 'idle') return startupStatus.value;
    if (!summary.value) return 'idle';
    if (running.value || runState.value === 'Running' || runState.value === 'Aborting') return 'running';
    return runState.value.toLowerCase();
  });

  let realtime: ReturnType<typeof createExecutionRealtime> | null = null;
  let realtimeConnect: Promise<void> | null = null;
  let lease: ReturnType<typeof createExecutionLease> | null = null;
  let leaseConnect: Promise<void> | null = null;
  let pendingEvents: ExecutionEventEnvelope[] = [];
  let starting = false;
  let statusTimer: ReturnType<typeof setInterval> | null = null;
  let elapsedTimer: ReturnType<typeof setInterval> | null = null;
  let refreshing = false;
  let connectPromise: Promise<void> | null = null;
  let runtimeLoaded = false;
  const ledger: ResultLedgerState = createResultLedgerState();
  const seenLogLines = new Set<string>();

  function syncResultLedger() {
    resultTables.value = ledger.tables.slice();
    legacyResultRows.value = ledger.legacyResults.slice();
  }

  function errorMessage(error: unknown) {
    return error instanceof Error ? error.message : String(error);
  }

  function rememberExecutionError(error: unknown) {
    if (isRemoteAuthenticationFailure(error, accessMode.value)) return;
    lastError.value = errorMessage(error);
  }

  function clearExecutionErrorFeedback() {
    lastError.value = '';
    startupError.value = '';
    clearErrorNotifications();
  }

  function persistExecutionState() {
    if (!sessionId.value) return;
    saveExecutionState({
      version: 1,
      sessionId: sessionId.value,
      ...(ownerToken.value ? { ownerToken: ownerToken.value } : {}),
      selectedProfileId: selectedProfileId.value,
      selectedPlanId: selectedPlanId.value || null,
      pendingStart: pendingStart.value,
      run: runtimeRun.value
    });
  }

  function makeSummary(display: RunDisplay, runStartedAt = ''): RunSummary {
    return {
      serialNumber: display.serialNumber,
      productCode: display.productCode,
      tapPlanName: display.planName,
      profile: display.profileName,
      startTime: runStartedAt ? localTime(runStartedAt) : '--:--:--',
      stopTime: '--:--:--',
      duration: '0 s',
      verdict: 'Running'
    };
  }

  /** Clear the live result projection without touching the recovery intent or backend run. */
  function resetRunPresentation(display: RunDisplay | null, runStartedAt = '') {
    testItems.value = [];
    stepRuns.value = [];
    resetResultLedger(ledger);
    syncResultLedger();
    logs.value = [];
    currentRunId.value = '';
    currentStepId.value = '';
    lastSequence.value = 0;
    lastControlSequence.value = 0;
    lastResultSequence.value = 0;
    completedTestCases.value = 0;
    totalTestCases.value = display?.totalTestCases ?? null;
    elapsedSeconds.value = 0;
    startedAt.value = display ? runStartedAt : '';
    endedAt.value = '';
    authoritativeRunDurationMs.value = null;
    finalVerdict.value = undefined;
    seenLogLines.clear();
    runState.value = display ? 'Running' : 'Ready';
    summary.value = display ? makeSummary(display, runStartedAt) : null;
  }

  function makeDisplay(input: StartRunInput, profile: ProfileDefinition): RunDisplay {
    const plan = plans.value.find((item) => item.id === input.planId);
    return {
      serialNumber: input.dutLookup.snapshot.serialNumber.trim(),
      productCode: input.dutLookup.snapshot.productCode.trim(),
      planId: input.planId,
      planName: plan?.name ?? '',
      profileId: profile.id,
      profileName: profile.name,
      totalTestCases: plan?.stepCount ?? null
    };
  }

  function makeStartRequest(input: StartRunInput): PersistedStartRunRequest {
    return buildStartRunPayload(input.dutLookup, settingsStore.settings, crypto.randomUUID());
  }

  function pendingStartMatches(input: Pick<StartRunInput, 'serialNumber' | 'productCode' | 'planId' | 'profileId'>) {
    const pending = pendingStart.value;
    if (!pending) return false;
    return pending.display.serialNumber === input.serialNumber.trim()
      && pending.display.productCode === input.productCode.trim()
      && pending.display.planId === input.planId
      && pending.display.profileId === input.profileId;
  }

  function forgetRuntimeProjection() {
    stopTimers();
    resetRunPresentation(null);
    pendingStart.value = null;
    runtimeRun.value = null;
    dutSnapshot.value = null;
    startupError.value = '';
    running.value = false;
    busy.value = false;
  }

  /** The saved session cannot be resumed by this tab. Drop only its local recovery data. */
  function discardPersistedSession() {
    runtimeLoaded = true;
    releaseExecutionOwnership();
    clearExecutionState();
    sessionId.value = '';
    selectedProfileId.value = '';
    selectedPlanId.value = '';
    forgetRuntimeProjection();
  }

  /**
   * Restore the tab's session before creating a new one. A 404 means the API
   * lost this session (for example after an API restart); a remote 403 means
   * another signed-in identity owns it. Both make the saved record unusable,
   * so it is discarded. Transport/5xx failures are left retryable.
   */
  async function restorePersistedSession() {
    if (runtimeLoaded) return;
    const stored = loadExecutionState();
    if (!stored || !stored.ownerToken || !(await acquireExecutionOwnership(stored.sessionId))) {
      runtimeLoaded = true;
      if (stored) clearExecutionState();
      return;
    }
    try {
      const session = await api.getSession(stored.sessionId);
      runtimeLoaded = true;
      sessionId.value = session.sessionId;
      ownerToken.value = stored.ownerToken;
      selectedProfileId.value = session.currentProfileId || stored.selectedProfileId;
      selectedPlanId.value = session.currentPlanId || stored.selectedPlanId || '';
      pendingStart.value = stored.pendingStart;
      runtimeRun.value = stored.run;
      dutSnapshot.value = stored.run?.snapshot ?? stored.pendingStart?.snapshot ?? null;
      if (stored.run) {
        resetRunPresentation(stored.run.display, stored.run.startedAt);
        currentRunId.value = stored.run.runId;
      } else if (stored.pendingStart) {
        resetRunPresentation(stored.pendingStart.display);
      } else {
        runState.value = session.state;
      }
    } catch (error) {
      if (isUnrecoverableExecutionSession(error, accessMode.value)) {
        discardPersistedSession();
        return;
      }
      throw error;
    }
  }

  async function restoreRunFromServer(context: RuntimeRun) {
    const isCurrent = () => sessionId.value === context.sessionId && currentRunId.value === context.runId;
    try {
      const status = await api.getRunStatus(context.sessionId, context.runId);
      if (!isCurrent()) return;
      startedAt.value = status.startedAt || context.startedAt || startedAt.value;
      if (summary.value) summary.value.startTime = localTime(startedAt.value);
      // A terminal status calls finishRun() from applyStatus(). Setting running
      // first gives a restored completed/aborted run the same finalisation path.
      running.value = true;
      applyStatus(status);
      try {
        await appendResultsFromApi();
      } catch (error) {
        rememberExecutionError(error);
      }
      await syncSnapshot();
      if (!isCurrent()) return;
      if (isTerminal(runState.value)) {
        try {
          await appendLogsFromApi();
        } catch (error) {
          rememberExecutionError(error);
        }
        finishRun();
      } else {
        startTimers();
        void refreshStatus();
      }
    } catch (error) {
      if (error instanceof ExecutionApiError && error.status === 404) {
        forgetRuntimeProjection();
        persistExecutionState();
        return;
      }
      rememberExecutionError(error);
      if (isCurrent() && running.value && !isTerminal(runState.value)) startTimers();
    }
  }

  async function resumePersistedExecution() {
    if (runtimeRun.value && currentRunId.value) {
      await restoreRunFromServer(runtimeRun.value);
      return;
    }
    const pending = pendingStart.value;
    if (!pending) return;
    if (!summary.value) resetRunPresentation(pending.display);
    try {
      await submitPendingStart();
    } catch {
      // The intent remains durable and the progress status shows the error;
      // the operator can retry it or the next reload can replay it with the same key.
    }
  }

  async function connect() {
    if (connectPromise) return connectPromise;
    connectPromise = connectInternal().finally(() => { connectPromise = null; });
    return connectPromise;
  }

  async function connectInternal() {
    if (backendConnection.value === 'checking') return;
    backendConnection.value = 'checking';
    connectionError.value = '';
    connectionAttempts.value = 0;

    for (let attempt = 1; attempt <= appConfig.connectionAttempts; attempt++) {
      connectionAttempts.value = attempt;
      try {
        await api.checkConnection();
        backendConnection.value = 'connected';
        break;
      } catch (error) {
        if (attempt === appConfig.connectionAttempts) {
          backendConnection.value = 'disconnected';
          connectionError.value = `Unable to connect to the execution backend after ${appConfig.connectionAttempts} attempts. Refresh the page to try again. ${error instanceof Error ? error.message : String(error)}`;
          return;
        }
        await new Promise((resolve) => setTimeout(resolve, appConfig.connectionRetryDelayMs));
      }
    }

    restoring.value = true;
    try {
      const access = await api.getExecutionAccessMode();
      accessMode.value = access.mode;
      if (access.mode === 'RemoteAuthenticated') {
        // A login is tab-scoped and must still be valid; the server is the final authority
        // when the first protected request is made.
        if (!restoreExecutionAccess()) {
          authenticated.value = false;
          clearExecutionErrorFeedback();
          return;
        }
        authenticated.value = true;
      } else {
        authenticated.value = true;
        clearExecutionAccess();
        // In LocalTrusted mode the page's owner token is also its Execution API capability.
        const stored = loadExecutionState();
        if (stored?.ownerToken) setLocalExecutionAccessToken(stored.ownerToken);
      }
      await restorePersistedSession();
      await ensureSession();
      await connectLease();
      await connectRealtime();
      if (currentRunId.value && realtime) {
        try {
          await realtime.joinRun(currentRunId.value);
        } catch {
          // SignalR is an accelerator; the status/results/log polling path remains available.
        }
      }
      await loadProfiles();
      await resumePersistedExecution();
    } catch (error) {
      if (accessMode.value === 'LocalTrusted' && !getExecutionAccessToken()) {
        // A fresh local session is being provisioned by the unauthorized handler.
        backendConnection.value = 'unchecked';
        connectionError.value = '';
        return;
      }
      if (isRemoteAuthorizationFailure(error, accessMode.value)) {
        handleUnauthorized('Your account cannot operate Execution. Sign in again.');
        return;
      }
      backendConnection.value = 'disconnected';
      connectionError.value = `Backend connected, but the operator session could not be initialized: ${error instanceof Error ? error.message : String(error)}`;
    } finally {
      restoring.value = false;
    }
  }

  async function ensureSession() {
    if (sessionId.value) return sessionId.value;
    const session = await api.createSession();
    if (!session.ownerToken || !(await acquireExecutionOwnership(session.sessionId))) {
      await api.deleteSession(session.sessionId).catch(() => undefined);
      throw new Error('Unable to establish exclusive ownership of this execution page.');
    }
    sessionId.value = session.sessionId;
    ownerToken.value = session.ownerToken;
    if (accessMode.value === 'LocalTrusted') setLocalExecutionAccessToken(session.ownerToken);
    runState.value = session.state;
    persistExecutionState();
    return sessionId.value;
  }

  async function login() {
    if (authBusy.value) return;
    authBusy.value = true;
    authError.value = '';
    try {
      const access = await api.loginExecution(authUsername.value.trim(), authPassword.value);
      storeExecutionAccess(access);
      authUsername.value = access.username;
      authPassword.value = '';
      clearExecutionErrorFeedback();
      authenticated.value = true;
      backendConnection.value = 'unchecked';
      connectionError.value = '';
      await connect();
    } catch (error) {
      authenticated.value = false;
      authError.value = error instanceof ExecutionApiError && error.status === 401
        ? 'Invalid username or password.'
        : errorMessage(error);
    } finally {
      authBusy.value = false;
    }
  }

  function logout() {
    releaseSession();
    clearExecutionAccess();
    clearExecutionErrorFeedback();
    authenticated.value = false;
    authPassword.value = '';
    authError.value = '';
    backendConnection.value = accessMode.value === 'RemoteAuthenticated' ? 'unchecked' : backendConnection.value;
    connectionError.value = '';
  }

  /** Release transports bound to a lost session before the next Start creates a new one. */
  function disconnectExecutionClients() {
    if (lease) {
      const client = lease;
      lease = null;
      leaseConnect = null;
      void client.disconnect().catch(() => undefined);
    }
    if (realtime) {
      const client = realtime;
      realtime = null;
      realtimeConnect = null;
      void client.disconnect().catch(() => undefined);
    }
  }

  /** Lost authority (expired/revoked JWT or a denied remote identity): return to the guarded UI. */
  function handleUnauthorized(message = 'Your session has expired. Sign in again.') {
    if (accessMode.value === 'LocalTrusted') {
      // The local page capability is lost when the API restarts. Drop the old
      // session/run guards and acquire a new local session instead of leaving a
      // stale owner token that fails after every refresh.
      clearExecutionErrorFeedback();
      disconnectExecutionClients();
      clearExecutionState();
      releaseExecutionOwnership();
      runtimeLoaded = false;
      restoring.value = false;
      forgetRuntimeProjection();
      sessionId.value = '';
      ownerToken.value = '';
      selectedProfileId.value = '';
      selectedPlanId.value = '';
      backendConnection.value = 'unchecked';
      connectionError.value = '';
      window.setTimeout(() => { void connect(); }, 0);
      return;
    }
    if (accessMode.value !== 'RemoteAuthenticated') return;
    authenticated.value = false;
    authPassword.value = '';
    authError.value = message;
    clearExecutionErrorFeedback();
    backendConnection.value = 'connected';
    connectionError.value = '';
    disconnectExecutionClients();
    clearExecutionState();
    releaseExecutionOwnership();
    runtimeLoaded = false;
    restoring.value = false;
    forgetRuntimeProjection();
    sessionId.value = '';
    ownerToken.value = '';
    selectedProfileId.value = '';
    selectedPlanId.value = '';
  }

  async function connectLease() {
    if (!sessionId.value || !ownerToken.value) throw new Error('Execution page ownership is not initialized.');
    if (!lease) {
      lease = createExecutionLease(sessionId.value, ownerToken.value, {
        onRejected: () => {
          backendConnection.value = 'disconnected';
          connectionError.value = 'Execution page ownership is no longer valid. Reload the page to start a new session.';
        }
      });
    }
    if (!leaseConnect) {
      leaseConnect = lease.connect().finally(() => { leaseConnect = null; });
    }
    await leaseConnect;
  }

  async function connectRealtime() {
    if (!realtime) {
      realtime = createExecutionRealtime({
        onBatch: handleBatch,
        onStateChanged: (state) => {
          if (state === 'connected' || state === 'disconnected' || state === 'reconnecting') {
            connectionState.value = state;
            if (state === 'connected' && currentRunId.value) void syncSnapshot();
          }
        }
      }, sessionId.value);
    }

    if (!realtimeConnect) {
      realtimeConnect = realtime.connect().finally(() => { realtimeConnect = null; });
    }
    await realtimeConnect;
  }

  async function loadProfiles() {
    const [list, overview] = await Promise.all([api.getProfiles(), api.getSettingsOverview()]);
    defaultResultDisplay.value = overview.resultDisplay ?? null;
    profiles.value = list.map((profile: ProfileSummaryResponse) => ({
      id: profile.profileId,
      name: profile.name,
      version: profile.version,
      description: profile.description,
      operatingMode: profile.operatingMode,
      details: profile.details
    }));
    if (!profiles.value.some((profile) => profile.id === selectedProfileId.value)) {
      const backendCurrent = profiles.value.find((profile) => profile.name === overview.currentProfile);
      const preferred = profiles.value.find((profile) => profile.id === settingsStore.settings.defaultProfileId)
        ?? backendCurrent
        ?? profiles.value[0];
      selectedProfileId.value = preferred?.id ?? '';
    }
    persistExecutionState();
  }

  async function selectProfile(profileId: string) {
    if (locked.value) throw new Error('The profile cannot be changed while a test is running.');
    if (!profileId) return;
    busy.value = true;
    lastError.value = '';
    try {
      await ensureSession();
      await api.selectProfile(sessionId.value, profileId);
      const selected = profiles.value.find((profile) => profile.id === profileId);
      if (selected) await api.selectBenchProfile(selected.name);
      selectedProfileId.value = profileId;
      settingsStore.setDefaultProfile(profileId);
      persistExecutionState();
    } catch (error) {
      rememberExecutionError(error);
      throw error;
    } finally {
      busy.value = false;
    }
  }

  async function searchPlans(productCode: string): Promise<TapPlanDefinition[]> {
    if (!productCode.trim()) return [];
    const list = await api.getPlansForProduct(productCode.trim());
    plans.value = list.map((plan: PlanSummaryResponse) => ({
      id: plan.planId,
      name: plan.name,
      version: plan.version,
      fileName: plan.fileName,
      productCodes: plan.productCodes,
      stepCount: plan.stepCount
    }));
    return plans.value;
  }

  async function lookupDutInfo(input: { serialNumber: string; productCode: string }): Promise<DutInfoLookupResponse> {
    const serialNumber = input.serialNumber.trim();
    const productCode = input.productCode.trim();
    if (!serialNumber || !productCode) throw new Error('Serial number and product code are required.');
    const response = await api.lookupDutInfo({ serialNumber, productCode });
    return parseDutInfoLookupResponse(response, { serialNumber, productCode });
  }

  async function startRun(input: StartRunInput) {
    if (busy.value || restoring.value) throw new Error('A test operation is already in progress.');
    if (running.value) throw new Error('A test operation is already in progress.');
    if (pendingStart.value) {
      if (!pendingStartMatches(input)) throw new Error('A previous start is awaiting confirmation. Retry it from the execution page before starting another test.');
      return submitPendingStart();
    }
    const profile = profiles.value.find((item) => item.id === input.profileId);
    if (!profile) throw new Error('Select a profile in Settings before starting the test.');
    if (!input.planId) throw new Error('Select a TapPlan before starting the test.');
    if (!input.dutLookup?.lookupId || !input.dutLookup.snapshot) {
      throw new Error('DUT information lookup is required before starting a test.');
    }

    const display = makeDisplay(input, profile);
    const request = makeStartRequest(input);
    resetRunPresentation(display);
    runtimeRun.value = null;
    pendingStart.value = { request, display, selectionReady: false, snapshot: input.dutLookup.snapshot };
    dutSnapshot.value = input.dutLookup.snapshot;
    startupError.value = '';
    lastError.value = '';
    persistExecutionState();
    return submitPendingStart();
  }

  async function submitPendingStart() {
    const pending = pendingStart.value;
    if (!pending) return;
    if (busy.value) throw new Error('A test operation is already in progress.');

    busy.value = true;
    startupError.value = '';
    lastError.value = '';
    starting = true;
    pendingEvents = [];
    try {
      let run: { runId: string; state: ExecutionLifecycleState; startedAt: string };
      try {
        await ensureSession();
        if (!summary.value) resetRunPresentation(pending.display);
        await connectLease();
        try {
          await connectRealtime();
        } catch {
          // SignalR is optional for starting; status/results/logs polling still works.
        }

        if (!pending.selectionReady) {
          await api.selectProfile(sessionId.value, pending.display.profileId);
          await api.selectPlan(sessionId.value, pending.display.planId);
          selectedProfileId.value = pending.display.profileId;
          selectedPlanId.value = pending.display.planId;
          // Persist this BEFORE the mutating start call. A retry after a lost
          // response must not re-select (which would change the active session).
          pending.selectionReady = true;
          persistExecutionState();
        }

        run = await api.startRun(sessionId.value, pending.request);
      } catch (error) {
        if (isRemoteAuthenticationFailure(error, accessMode.value)) throw error;
        const message = errorMessage(error);
        startupError.value = message;
        // Startup failures are shown in the progress area. Do not also raise a
        // global snackbar: it would cover the loading/error status and duplicate
        // the same message. Later run errors keep using lastError as before.
        if (isTransientExecutionError(error)) {
          // The runner may already have accepted the request. Keep the exact
          // request/key and show a startup error with retry instead of a failed run.
          running.value = false;
          if (!summary.value) resetRunPresentation(pending.display);
          persistExecutionState();
        } else {
          pendingStart.value = null;
          runtimeRun.value = null;
          dutSnapshot.value = null;
          currentRunId.value = '';
          running.value = false;
          runState.value = 'Failed';
          if (summary.value) {
            summary.value.verdict = 'Abort';
            summary.value.stopTime = localTime(new Date().toISOString());
          }
          if (error instanceof ExecutionApiError && error.status === 404) {
            disconnectExecutionClients();
            releaseExecutionOwnership();
            sessionId.value = '';
            ownerToken.value = '';
            clearExecutionState();
          } else {
            persistExecutionState();
          }
        }
        throw error;
      }

      pendingStart.value = null;
      if (!summary.value) resetRunPresentation(pending.display, run.startedAt);
      currentRunId.value = run.runId;
      runtimeRun.value = {
        runId: run.runId,
        sessionId: sessionId.value,
        startedAt: run.startedAt,
        display: { ...pending.display },
        ...(pending.snapshot ? { snapshot: pending.snapshot } : {})
      };
      dutSnapshot.value = pending.snapshot ?? dutSnapshot.value;
      runState.value = run.state;
      startedAt.value = run.startedAt;
      if (summary.value) summary.value.startTime = localTime(run.startedAt);
      running.value = true;
      persistExecutionState();
      try {
        if (realtime) await realtime.joinRun(run.runId);
      } catch {
        // The accepted run is already durable on the server; never turn a
        // realtime subscription failure into a start failure.
      }
      pendingEvents.forEach(consumeEnvelope);
      pendingEvents = [];
      startTimers();
      void syncSnapshot();
      void refreshStatus();
    } finally {
      starting = false;
      pendingEvents = [];
      busy.value = false;
    }
  }

  async function retryPendingStart() {
    return submitPendingStart();
  }

  async function stopRun() {
    if (!currentRunId.value || !sessionId.value || busy.value) return;
    busy.value = true;
    lastError.value = '';
    try {
      const status = await api.abortRun(sessionId.value, currentRunId.value);
      runState.value = status.state;
      if (status.verdict === 'Abort') finalVerdict.value = 'Abort';
    } finally {
      busy.value = false;
    }
  }

  function startTimers() {
    stopTimers();
    elapsedTimer = setInterval(() => updateElapsed(), 1000);
    statusTimer = setInterval(() => void refreshStatus(), 1000);
    updateElapsed();
  }

  function stopTimers() {
    if (statusTimer) { clearInterval(statusTimer); statusTimer = null; }
    if (elapsedTimer) { clearInterval(elapsedTimer); elapsedTimer = null; }
  }

  function updateElapsed() {
    if (!startedAt.value) return;
    const end = endedAt.value ? new Date(endedAt.value).getTime() : Date.now();
    elapsedSeconds.value = Math.max(0, Math.floor((end - new Date(startedAt.value).getTime()) / 1000));
    if (summary.value) summary.value.duration = `${elapsedSeconds.value} s`;
  }

  async function refreshStatus() {
    if (refreshing || !sessionId.value || !currentRunId.value) return;
    refreshing = true;
    const runId = currentRunId.value;
    try {
      const status = await api.getRunStatus(sessionId.value, currentRunId.value);
      if (runId !== currentRunId.value) return;
      applyStatus(status);
      await appendResultsFromApi();
      if (isTerminal(runState.value)) {
        await appendLogsFromApi();
        finishRun();
      }
    } catch (error) {
      if (error instanceof ExecutionApiError && error.status === 404) {
        // The API lost this run/session (normally after a restart). Converge to
        // a clear terminal state and release every guard/timer so a new start can
        // create a fresh session; a late result/log response follows this path too.
        const message = 'The Execution service no longer has this run. The service may have restarted; the previous run was lost.';
        const previousSummary = summary.value ? { ...summary.value } : null;
        disconnectExecutionClients();
        clearExecutionState();
        releaseExecutionOwnership();
        forgetRuntimeProjection();
        runtimeLoaded = false;
        sessionId.value = '';
        ownerToken.value = '';
        selectedProfileId.value = '';
        selectedPlanId.value = '';
        runState.value = 'Terminated';
        endedAt.value = new Date().toISOString();
        finalVerdict.value = 'Abort';
        if (previousSummary) {
          previousSummary.stopTime = localTime(endedAt.value);
          previousSummary.verdict = 'Abort';
          summary.value = previousSummary;
        }
        lastError.value = message;
        return;
      }
      rememberExecutionError(error);
    } finally {
      refreshing = false;
    }
  }

  function applyStatus(status: RunStatusResponse) {
    if (status.runId !== currentRunId.value) return;
    if (status.startedAt) {
      startedAt.value = status.startedAt;
    }
    if (isTerminal(status.state)) {
      runState.value = status.state;
      endedAt.value = status.endedAt ?? endedAt.value ?? new Date().toISOString();
      if (status.verdict) finalVerdict.value = parseVerdict(status.verdict) === 'NotSet' ? undefined : parseVerdict(status.verdict) as 'Pass' | 'Fail' | 'Abort' | 'Inconclusive';
      if (status.error) lastError.value = status.error;
      // A terminal status poll is authoritative even if the realtime RunCompleted event was
      // missed during reconnect. Finish the UI instead of leaving it stuck in Running.
      if (running.value) finishRun();
    } else if (!isTerminal(runState.value)) {
      runState.value = status.state;
    }
  }

  function finishRun() {
    running.value = false;
    stopTimers();
    updateElapsed();
    // DUT attributes can contain provider data unrelated to displayed results.
    // Keep the preview only while this tab can still resume the active run.
    dutSnapshot.value = null;
    if (runtimeRun.value?.snapshot) {
      const { snapshot: _finishedSnapshot, ...finishedRun } = runtimeRun.value;
      runtimeRun.value = finishedRun;
    }
    if (summary.value && authoritativeRunDurationMs.value !== null) {
      summary.value.duration = formatPlanDurationMs(authoritativeRunDurationMs.value);
    }
    const projection = projectFinishedRun({
      runState: runState.value,
      finalVerdict: finalVerdict.value as FinalRunVerdict | undefined,
      showLastCycleOnly: settingsStore.settings.showLastCycleOnly,
      testItems: testItems.value,
      stepResults: stepResults.value
    });
    finalVerdict.value = projection.finalVerdict;
    if (summary.value) {
      summary.value.stopTime = localTime(endedAt.value || new Date().toISOString());
      summary.value.verdict = projection.summaryVerdict;
    }
    testItems.value.forEach((item) => {
      if (item.status === 'Running') {
        item.status = projection.runningItemStatus;
      }
    });
    currentStepId.value = '';
    persistExecutionState();
  }

  function handleBatch(batch: ExecutionEventBatch) {
    if (batch.stream === 'Logs') {
      applyLogBatch(batch.events);
      return;
    }
    for (const envelope of batch.events) {
      if (typeof envelope.sequence === 'number' && envelope.sequence > 0) {
        // Sequence is diagnostic/recovery metadata. Do not discard a lower
        // sequence: control and result streams are delivered independently,
        // and a RunCompleted can legitimately overtake a queued StepFinished.
        if (batch.stream === 'Control') lastControlSequence.value = Math.max(lastControlSequence.value, envelope.sequence);
        else lastResultSequence.value = Math.max(lastResultSequence.value, envelope.sequence);
        lastSequence.value = Math.max(lastSequence.value, envelope.sequence);
      }
      handleEnvelope(envelope);
    }
  }

  async function syncSnapshot() {
    if (!sessionId.value || !currentRunId.value) return;
    const runId = currentRunId.value;
    try {
      const snapshot = await api.getRunSnapshot(sessionId.value, runId);
      if (runId !== currentRunId.value) return;
      applySnapshot(snapshot);
    } catch {
      // The periodic status poll remains a fallback if the snapshot request fails.
    }
  }

  function applySnapshot(snapshot: RunSnapshotResponse) {
    lastSequence.value = Math.max(lastSequence.value, snapshot.lastSequence);
    lastControlSequence.value = Math.max(lastControlSequence.value, snapshot.lastControlSequence ?? 0);
    lastResultSequence.value = Math.max(lastResultSequence.value, snapshot.lastResultSequence ?? 0);
    currentStepId.value = snapshot.currentStepId ?? '';
    completedTestCases.value = snapshot.completedSteps;
    if (snapshot.totalSteps > 0) totalTestCases.value = snapshot.totalSteps;
    for (const state of snapshot.steps) {
      // Late snapshots can still mention a StepRun that last-cycle mode has
      // already retired locally. Never let them resurrect it or its status.
      if (state.stepRunId && isStepRunRetired(ledger, state.stepRunId)) continue;
      let item = testItems.value.find((candidate) => candidate.stepId === state.stepId);
      if (!item) {
        // Snapshot rows do not carry the full plan tree. Create a flat fallback
        // row so a page recovered without the saved PlanLoaded replay still
        // shows progress; a later PlanLoaded replay restores the real tree.
        item = {
          stepId: state.stepId,
          name: state.stepName,
          path: state.stepName,
          type: '',
          depth: 0,
          isLeaf: true,
          status: 'Idle',
          durationMs: null,
          latestResult: null,
          resultCount: 0
        };
        testItems.value.push(item);
      }
      item.status = state.status as TestItem['status'];
      item.durationMs = state.durationMs ?? null;

      if (!state.stepRunId) continue;
      const run = stepRuns.value.find((candidate) => candidate.stepRunId === state.stepRunId);
      const startedAtMs = epochMs(state.startedAt);
      if (run) {
        run.status = state.status as TestItem['status'];
        if (state.durationMs !== null && state.durationMs !== undefined) run.durationMs = state.durationMs;
        if (run.startedAtMs === null) run.startedAtMs = startedAtMs;
        continue;
      }
      // After a reconnect the in-memory StepRun list can be empty. Restore a
      // running StepRun so the table can continue from the server start time.
      if (state.status === 'Running') {
        // Last-cycle mode: if a current run for this step is already active
        // locally, a late snapshot must not add an older run next to it.
        if (
          settingsStore.settings.showLastCycleOnly &&
          stepRuns.value.some((candidate) => candidate.stepId === state.stepId)
        ) {
          continue;
        }
        if (!ledger.seenStepRunIds.has(state.stepRunId)) {
          registerActiveStepRun(ledger, state.stepId, state.stepRunId);
        }
        stepRuns.value.push({
          stepId: state.stepId,
          stepRunId: state.stepRunId,
          status: 'Running',
          durationMs: null,
          startedAt: localTime(state.startedAt),
          startedAtMs
        });
      }
    }
    if (snapshot.state && isTerminal(snapshot.state)) runState.value = snapshot.state;
    applyLogBatch(snapshot.recentLogs.map((line) => ({
      eventType: 'LogLinePublished',
      sessionId: snapshot.sessionId,
      runId: snapshot.runId,
      timestamp: line.timestamp,
      payload: { level: line.level, message: line.message, timestamp: line.timestamp }
    })));
  }

  function handleEnvelope(envelope: ExecutionEventEnvelope) {
    if (!sessionId.value || envelope.sessionId !== sessionId.value) return;
    if (starting) {
      pendingEvents.push(envelope);
      return;
    }
    if (envelope.runId && currentRunId.value && envelope.runId !== currentRunId.value) return;
    consumeEnvelope(envelope);
  }

  function consumeEnvelope(envelope: ExecutionEventEnvelope) {
    const payload = envelope.payload ?? {};
    switch (envelope.eventType) {
      case 'PlanLoaded':
        applyPlanLoaded(payload);
        break;
      case 'StepStarted':
        applyStepStarted(payload);
        break;
      case 'StepFinished':
        applyStepFinished(payload);
        break;
      case 'ResultPublished':
        applyResult(payload, envelope.eventType);
        break;
      case 'LogLinePublished':
        applyLog(payload);
        break;
      case 'ErrorRaised':
        lastError.value = text(payload.message, 'The test engine reported an error.');
        break;
      case 'RunCompleted':
        applyRunCompleted(payload, envelope.timestamp);
        break;
      default:
        break;
    }
  }

  function applyPlanLoaded(payload: Record<string, unknown>) {
    const planName = text(payload.planName, summary.value?.tapPlanName ?? '');
    if (summary.value && planName) summary.value.tapPlanName = planName;
    const total = numberOrNull(payload.totalSteps);
    if (total !== null) totalTestCases.value = total;

    const steps = Array.isArray(payload.steps) ? payload.steps as Record<string, unknown>[] : [];
    if (steps.length === 0) return;

    // The poll fallback replays every persisted event, including PlanLoaded. Preserve the
    // live status/latest result instead of resetting the imported step rows.
    const previous = new Map(testItems.value.map((item) => [item.stepId, item]));
    testItems.value = steps.map((step) => {
      const stepId = text(step.stepId, '');
      const existing = previous.get(stepId);
      const matchingResults = stepResults.value.filter((result) => result.stepId === stepId);
      const latest = matchingResults.length > 0 ? matchingResults[matchingResults.length - 1] : null;
      const path = text(step.path, text(step.name, 'Test step'));
      return {
        stepId,
        name: text(step.name, path),
        path,
        type: text(step.type, ''),
        depth: Math.max(0, (path.includes('\\') ? path.split('\\') : path.split(' / ')).length - 1),
        isLeaf: step.isLeaf !== false,
        status: existing?.status ?? 'Idle',
        durationMs: existing?.durationMs ?? null,
        latestResult: existing?.latestResult ?? latest,
        resultCount: existing?.resultCount ?? stepResults.value.filter((result) => result.stepId === stepId).length
      };
    });
    if (totalTestCases.value === null) {
      totalTestCases.value = steps.filter((step) => step.isLeaf !== false).length;
    }
  }

  function stepAndDescendants(stepId: string): Set<string> {
    const ids = new Set<string>();
    const start = testItems.value.findIndex((item) => item.stepId === stepId);
    if (start < 0) {
      if (stepId) ids.add(stepId);
      return ids;
    }
    const parent = testItems.value[start];
    ids.add(parent.stepId);
    for (let index = start + 1; index < testItems.value.length; index += 1) {
      const candidate = testItems.value[index];
      if (candidate.depth <= parent.depth) break;
      ids.add(candidate.stepId);
    }
    return ids;
  }

  function recalculateCompletedTestCases() {
    // Test cases are plan leaf steps, not StepRun executions. A repeated step keeps
    // one case identity while its results may be shown once or many times.
    const terminal = new Set(['Pass', 'Fail', 'Abort', 'Inconclusive', 'NotSet']);
    completedTestCases.value = testItems.value.filter((item) => item.isLeaf && terminal.has(item.status)).length;
  }

  function resetItemsInSteps(ids: ReadonlySet<string>) {
    for (const item of testItems.value) {
      if (!ids.has(item.stepId)) continue;
      item.status = 'Idle';
      item.durationMs = null;
      item.latestResult = null;
      item.resultCount = 0;
    }
  }

  /** Recompute an item's latest/count purely from semantic measurement rows. */
  function projectItemResult(stepId: string, stepRunId: string) {
    const item = findItem(stepId, stepRunId);
    if (!item) return;
    const matching = stepResults.value.filter((result) => result.stepId === stepId);
    item.resultCount = matching.length;
    item.latestResult = matching.length > 0 ? matching[matching.length - 1] : null;
  }

  /**
   * Apply a retirement/creation outcome from the pure ledger to the reactive
   * run/test-item presentation, then mirror tables into refs for Vue.
   */
  function applyLedgerOutcome(outcome: LedgerApplyOutcome, timestampRaw: unknown) {
    if (outcome.status !== 'applied') return;
    if (outcome.retiredRuns.length > 0 || outcome.prunedStepIds.length > 0) {
      const retiredRunIds = new Set(outcome.retiredRuns.map((run) => run.stepRunId));
      const prunedSteps = new Set(outcome.prunedStepIds);
      stepRuns.value = stepRuns.value.filter(
        (run) =>
          !retiredRunIds.has(run.stepRunId) && !(run.stepId && prunedSteps.has(run.stepId))
      );
      const affectedSteps = new Set<string>(outcome.prunedStepIds);
      for (const retired of outcome.retiredRuns) {
        if (retired.stepId) affectedSteps.add(retired.stepId);
      }
      if (affectedSteps.size > 0) resetItemsInSteps(affectedSteps);
      recalculateCompletedTestCases();
    }
    if (outcome.createdRun) {
      stepRuns.value.push({
        stepId: outcome.createdRun.stepId,
        stepRunId: outcome.createdRun.stepRunId,
        status: 'Running',
        durationMs: null,
        startedAt: localTime(timestampRaw),
        startedAtMs: epochMs(timestampRaw) ?? Date.now()
      });
    }
    syncResultLedger();
  }

  function pruneRepeatedStep(stepId: string) {
    if (!settingsStore.settings.showLastCycleOnly || !stepId) return;
    const ids = stepAndDescendants(stepId);
    const retired = retireStepRunsInSteps(ledger, ids);
    const retiredRunIds = new Set(retired.map((run) => run.stepRunId));
    stepRuns.value = stepRuns.value.filter(
      (run) => !retiredRunIds.has(run.stepRunId) && !(run.stepId && ids.has(run.stepId))
    );
    resetItemsInSteps(ids);
    recalculateCompletedTestCases();
    syncResultLedger();
  }

  function applyStepStarted(payload: Record<string, unknown>) {
    const stepId = text(payload.stepId, '');
    const stepRunId = text(payload.stepRunId, '');
    const item = findItem(stepId, stepRunId);
    if (!item) return;
    const existingRun = stepRuns.value.find((run) => run.stepRunId === stepRunId);
    if (stepRunId && isStepRunRetired(ledger, stepRunId)) {
      return;
    }
    if (stepRunId && ledger.seenStepRunIds.has(stepRunId) && !existingRun) {
      // Poll fallback replays old StepStarted events after they were pruned by
      // last-result mode. Do not let those replays replace the current run.
      return;
    }
    if (!existingRun) {
      // A new StepRun for the same TestStep means the step is repeating. In last-result
      // mode remove the previous run and, for a parent repeat, its whole subtree.
      pruneRepeatedStep(stepId);
      if (stepRunId) registerActiveStepRun(ledger, stepId, stepRunId);
      stepRuns.value.push({
        stepId,
        stepRunId,
        status: 'Running',
        durationMs: null,
        startedAt: localTime(payload.timestamp),
        startedAtMs: epochMs(payload.timestamp) ?? Date.now()
      });
    } else {
      if (stepRunId && !ledger.activeStepRunIds.has(stepRunId)) {
        registerActiveStepRun(ledger, stepId, stepRunId);
      }
      existingRun.status = 'Running';
    }
    item.status = 'Running';
    currentStepId.value = item.stepId;
  }

  function applyStepFinished(payload: Record<string, unknown>) {
    const stepId = text(payload.stepId, '');
    const stepRunId = text(payload.stepRunId, '');
    const status = parseVerdict(payload.verdict) === 'NotSet' ? (payload.verdict ? 'NotSet' : 'Pass') : parseVerdict(payload.verdict) as TestItem['status'];
    const run = stepRuns.value.find((candidate) => candidate.stepRunId === stepRunId);
    // A late StepFinished from a run replaced by last-result mode must not overwrite the
    // current run's status.
    if (stepRunId && isStepRunRetired(ledger, stepRunId)) return;
    if (settingsStore.settings.showLastCycleOnly && stepRunId && !run) return;
    const item = findItem(stepId, stepRunId);
    if (item) {
      item.status = status;
      item.durationMs = numberOrNull(payload.durationMs);
    }
    if (run) {
      run.status = status;
      run.durationMs = numberOrNull(payload.durationMs);
    }
    if (currentStepId.value === stepId) currentStepId.value = '';
    const completed = numberOrNull(payload.completedSteps);
    if (completed !== null) completedTestCases.value = Math.max(completedTestCases.value, completed);
    const total = numberOrNull(payload.totalSteps);
    if (total !== null) totalTestCases.value = total;
    recalculateCompletedTestCases();
  }

  function applyResult(payload: Record<string, unknown>, eventType: string) {
    const parsed = parseResultEventPayload(payload);
    if (parsed.kind === 'v2') {
      const table = parsed.table;
      const outcome = applyResultSnapshot(ledger, table, {
        showLastCycleOnly: settingsStore.settings.showLastCycleOnly,
        subtreeStepIds: table.stepId ? stepAndDescendants(table.stepId) : null
      });
      if (outcome.status === 'retired') return;
      applyLedgerOutcome(outcome, table.timestamp);
      if (table.stepId) projectItemResult(table.stepId, table.stepRunId);
      return;
    }
    if (parsed.kind === 'legacy') {
      for (const row of parsed.rows) {
        applyLegacyResultRow({ ...payload, ...row }, eventType);
      }
    }
  }

  function applyLegacyResultRow(payload: Record<string, unknown>, eventType: string) {
    const stepRunId = text(payload.stepRunId, '');
    const tableName = text(payload.tableName, '');
    const rowIndex = text(payload.rowIndex, '0');
    const key = `${eventType}:${stepRunId}:${tableName}:${rowIndex}:${text(payload.resultName, '')}:${text(payload.value, '')}`;
    const verdict = parseVerdict(payload.verdict);
    const resultStepId = text(payload.stepId, '');
    const result: ExecutionStepResult = {
      key,
      stepId: resultStepId,
      stepRunId,
      step: text(payload.stepName, text(payload.step, 'Test step')),
      resultName: text(payload.resultName, text(payload.tableName, 'Result')),
      low: text(payload.low),
      high: text(payload.high),
      unit: text(payload.unit, ''),
      result: text(payload.value, text(payload.result)),
      timestamp: localTime(payload.timestamp),
      duration: '--',
      verdict
    };
    const outcome = applyLegacyResult(ledger, result, {
      showLastCycleOnly: settingsStore.settings.showLastCycleOnly,
      subtreeStepIds: resultStepId ? stepAndDescendants(resultStepId) : null
    });
    if (outcome.status === 'retired') return;
    applyLedgerOutcome(outcome, payload.timestamp);
    if (resultStepId) projectItemResult(resultStepId, stepRunId);
  }

  function applyLogBatch(envelopes: ExecutionEventEnvelope[]) {
    if (!settingsStore.settings.showLogs || !envelopes.length) return;
    const accepted: ExecutionLogLine[] = [];
    for (const envelope of envelopes) {
      const payload = envelope.payload ?? {};
      const line: ExecutionLogLine = {
        level: parseLevel(payload.level),
        message: text(payload.message, ''),
        timestamp: localTime(payload.timestamp ?? envelope.timestamp)
      };
      if (levelValue(line.level) < levelValue(settingsStore.settings.logLevel)) continue;
      const key = `${line.timestamp}:${line.level}:${line.message}`;
      if (seenLogLines.has(key)) continue;
      seenLogLines.add(key);
      accepted.push(line);
    }
    if (seenLogLines.size > 20_000) seenLogLines.clear();
    if (!accepted.length) return;
    // One reactive update per batch instead of one per log line.
    logs.value.push(...accepted);
    if (logs.value.length > 2000) logs.value.splice(0, logs.value.length - 2000);
  }

  function applyLog(payload: Record<string, unknown>) {
    if (!settingsStore.settings.showLogs) return;
    const line: ExecutionLogLine = {
      level: parseLevel(payload.level),
      message: text(payload.message, ''),
      timestamp: localTime(payload.timestamp)
    };
    if (levelValue(line.level) < levelValue(settingsStore.settings.logLevel)) return;
    const key = `${line.timestamp}:${line.level}:${line.message}`;
    if (seenLogLines.has(key)) return;
    seenLogLines.add(key);
    logs.value.push(line);
    if (logs.value.length > 2000) logs.value.splice(0, logs.value.length - 2000);
  }

  function sortLogs() {
    logs.value.sort((left, right) => left.timestamp.localeCompare(right.timestamp));
  }

  function applyRunCompleted(payload: Record<string, unknown>, timestamp: string) {
    const state = String(payload.state ?? '');
    if (state === 'Terminated') runState.value = 'Terminated';
    else if (state === 'Failed') runState.value = 'Failed';
    else if (state === 'Completed') runState.value = 'Completed';
    else runState.value = 'Completed';

    const verdict = parseVerdict(payload.verdict);
    if (verdict !== 'NotSet') finalVerdict.value = verdict as 'Pass' | 'Fail' | 'Abort' | 'Inconclusive';
    else if (stepResults.value.some((item) => item.verdict === 'Fail')) finalVerdict.value = 'Fail';
    else if (stepResults.value.some((item) => item.verdict === 'Abort')) finalVerdict.value = 'Abort';
    else if (stepResults.value.some((item) => item.verdict === 'Pass')) finalVerdict.value = 'Pass';
    else finalVerdict.value = 'Inconclusive';

    const candidate = new Date(text(timestamp, '')).getTime();
    if (!endedAt.value || Number.isNaN(new Date(endedAt.value).getTime()) || candidate >= new Date(endedAt.value).getTime()) {
      endedAt.value = timestamp;
    }
    if (payload.error) lastError.value = String(payload.error);
    const planDurationMs = numberOrNull(payload.durationMs);
    if (planDurationMs !== null) authoritativeRunDurationMs.value = planDurationMs;
    finishRun();
    if (planDurationMs !== null && summary.value) {
      summary.value.duration = formatPlanDurationMs(planDurationMs);
    }
    void refreshStatus();
  }

  async function appendResultsFromApi() {
    if (!sessionId.value || !currentRunId.value) return;
    const runId = currentRunId.value;
    const response = await api.getRunResults(sessionId.value, runId);
    if (runId !== currentRunId.value) return;
    for (const item of response.results) {
      let payload: Record<string, unknown>;
      try {
        const parsed = JSON.parse(item.value) as unknown;
        payload = parsed && typeof parsed === 'object' ? parsed as Record<string, unknown> : { value: item.value };
      } catch {
        payload = { value: item.value };
      }
      // RunCompleted payloads carry endedAt, not timestamp. Using the fallback start time
      // here used to collapse the finished duration back to zero during poll replay.
      const eventTimestamp = item.key === 'RunCompleted'
        ? text(payload.endedAt, new Date().toISOString())
        : text(payload.timestamp, startedAt.value);
      consumeEnvelope({
        eventType: item.key,
        sessionId: sessionId.value,
        runId,
        timestamp: eventTimestamp,
        payload
      });
    }
  }

  async function appendLogsFromApi() {
    if (!sessionId.value || !currentRunId.value) return;
    const runId = currentRunId.value;
    const response = await api.getRunLogs(sessionId.value, runId);
    if (runId !== currentRunId.value) return;
    for (const item of response.logs) {
      applyLog({ level: item.level, message: item.message, timestamp: item.timestamp });
    }
    sortLogs();
  }

  function findItem(stepId: string, stepRunId: string): TestItem | undefined {
    return testItems.value.find((item) => item.stepId === stepId)
      ?? testItems.value.find((item) => stepRunId && item.stepId === stepRunId);
  }

  function cancelPending() {
    stopTimers();
    running.value = false;
  }

  /**
   * Explicitly dispose this tab's session and clear recovery data. Page unmount
   * and refresh deliberately do NOT call this: a run can outlive the page, and
   * a reconnect resumes the same session/run. The API still owns final cleanup
   * when its host stops.
   */
  function releaseSession() {
    const id = sessionId.value;
    if (id) {
      void api.deleteSession(id).catch(() => undefined);
    }
    clearExecutionState();
    releaseExecutionOwnership();
    disconnectExecutionClients();
    runtimeLoaded = false;
    restoring.value = false;
    forgetRuntimeProjection();
    sessionId.value = '';
    ownerToken.value = '';
    selectedProfileId.value = '';
    selectedPlanId.value = '';
  }

  setExecutionUnauthorizedHandler(handleUnauthorized);

  return {
    backendConnection,
    connectionError,
    connectionAttempts,
    connectionState,
    accessMode,
    authenticated,
    authUsername,
    authPassword,
    authError,
    authBusy,
    sessionId,
    profiles,
    plans,
    selectedProfileId,
    selectedPlanId,
    currentProfile,
    runState,
    currentRunId,
    running,
    busy,
    locked,
    restoring,
    pendingStart,
    runtimeRun,
    dutSnapshot,
    pendingStartMatches,
    startupError,
    startupStatus,
    lastError,
    summary,
    testItems,
    stepRuns,
    stepResults,
    resultTables,
    defaultResultDisplay,
    legacyResultRows,
    logs,
    filteredLogs,
    completedTestCases,
    totalTestCases,
    testProgressPercent,
    currentStepId,
    activeStep,
    elapsedSeconds,
    startedAt,
    stateLabel,
    finalVerdict,
    connect,
    login,
    logout,
    loadProfiles,
    selectProfile,
    searchPlans,
    lookupDutInfo,
    startRun,
    retryPendingStart,
    stopRun,
    cancelPending,
    releaseSession
  };
});
