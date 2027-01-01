export type ExecutionLifecycleState =
  | 'Created'
  | 'Ready'
  | 'Running'
  | 'Paused'
  | 'Aborting'
  | 'Completed'
  | 'Failed'
  | 'Terminated';

export function normalizeLifecycleState(value: unknown): ExecutionLifecycleState {
  const states: ExecutionLifecycleState[] = ['Created', 'Ready', 'Running', 'Paused', 'Aborting', 'Completed', 'Failed', 'Terminated'];
  const state = typeof value === 'number' ? states[value] : states.find((item) => item.toLowerCase() === String(value).toLowerCase());
  if (!state) throw new Error(`Unknown backend execution state: ${String(value)}`);
  return state;
}

export interface PlanSummaryResponse {
  planId: string;
  name: string;
  version: string;
  fileName: string;
  productCodes: string[];
  stepCount: number;
}

export interface ProfileResourceInfo {
  name: string;
  type: string;
  settings: Record<string, string>;
}

export interface ProfileStepSettingInfo {
  step: string;
  property: string;
  value: string;
}

export interface ProfileDetailsResponse {
  instruments: ProfileResourceInfo[];
  dut: ProfileResourceInfo[];
  resultListeners: string[];
  stepSettings: ProfileStepSettingInfo[];
}

export interface ProfileSummaryResponse {
  profileId: string;
  name: string;
  version: string;
  description: string;
  operatingMode: string;
  details: ProfileDetailsResponse;
}

export interface CreateSessionResponse {
  sessionId: string;
  createdAt: string;
  state: ExecutionLifecycleState;
  ownerToken?: string | null;
}

export interface SessionResponse {
  sessionId: string;
  createdAt: string;
  state: ExecutionLifecycleState;
  currentPlanId: string | null;
  currentProfileId: string | null;
}

export interface StartRunResponse {
  runId: string;
  state: ExecutionLifecycleState;
  startedAt: string;
}

export interface RunStatusResponse {
  runId: string;
  sessionId: string;
  state: ExecutionLifecycleState;
  startedAt: string | null;
  endedAt: string | null;
  verdict: string | null;
  error: string | null;
}

export interface RunResultItem {
  key: string;
  value: string;
}

export interface RunResultsResponse {
  runId: string;
  results: RunResultItem[];
}

export interface RunLogItem {
  logId: string;
  runId: string;
  level: 'Trace' | 'Debug' | 'Information' | 'Warning' | 'Error' | 'Critical';
  message: string;
  timestamp: string;
}

export interface RunLogsResponse {
  runId: string;
  logs: RunLogItem[];
}

export interface ExecutionEventEnvelope {
  eventType: string;
  sessionId: string;
  runId: string | null;
  timestamp: string;
  payload: Record<string, unknown>;
  sequence?: number;
}

export type ExecutionStream = 'Control' | 'Results' | 'Logs';

export interface ExecutionEventBatch {
  stream: ExecutionStream;
  startSequence: number;
  endSequence: number;
  events: ExecutionEventEnvelope[];
  dropped?: number;
}

export interface RunStepState {
  stepId: string;
  stepName: string;
  status: string;
  stepRunId?: string | null;
  verdict?: string | null;
  durationMs?: number | null;
  startedAt?: string | null;
}

export interface RunSnapshotResponse {
  runId: string;
  sessionId: string;
  state: ExecutionLifecycleState;
  currentStepId: string | null;
  currentStepRunId: string | null;
  completedSteps: number;
  totalSteps: number;
  lastSequence: number;
  steps: RunStepState[];
  recentLogs: RunLogItem[];
  droppedLogs?: number;
  lastControlSequence?: number;
  lastResultSequence?: number;
  lastLogSequence?: number;
}

export interface DutContextSnapshot {
  schemaVersion: string;
  snapshotId: string;
  serialNumber: string;
  productCode: string;
  source: string;
  upstreamRevision: string | null;
  retrievedAt: string;
  attributes: Record<string, unknown>;
}

export interface DutInfoLookupRequest {
  serialNumber: string;
  productCode: string;
}

export interface DutInfoLookupResponse {
  lookupId: string;
  expiresAt: string;
  snapshot: DutContextSnapshot;
}
