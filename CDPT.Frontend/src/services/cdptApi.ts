import { appConfig } from '@/config';
import { loggedFetch } from '@/logging/http';
import { normalizeLifecycleState } from '@/types/backend';
import { ExecutionApiError } from './executionErrors';
import { getExecutionAccessToken, notifyExecutionUnauthorized } from './executionAuth';
import type {
  CreateSessionResponse,
  DutInfoLookupRequest,
  DutInfoLookupResponse,
  ExecutionLifecycleState,
  PlanSummaryResponse,
  ProfileSummaryResponse,
  RunLogsResponse,
  RunResultsResponse,
  RunSnapshotResponse,
  RunStatusResponse,
  SessionResponse,
  StartRunResponse
} from '@/types/backend';

export interface StartRunRequest {
  dutLookupId: string;
  /** Optional identity echo of the looked-up snapshot. */
  serialNumber?: string;
  /** Optional identity echo of the looked-up snapshot. */
  productCode?: string;
  showLogs: boolean;
  logLevel: string;
  idempotencyKey?: string;
}

export interface ExecutionAccessMode {
  mode: 'LocalTrusted' | 'RemoteAuthenticated';
  requiresLogin: boolean;
}

export interface ExecutionLoginResponse {
  token: string;
  username: string;
  expiresAt: string;
}

export { ExecutionApiError, isTransientExecutionError } from './executionErrors';

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const url = `${appConfig.executionApiBaseUrl.replace(/\/$/, '')}${path}`;
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  headers.set('X-CDPT-Local-Request', '1');
  if (init.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
  const accessToken = getExecutionAccessToken();
  if (accessToken && !headers.has('Authorization')) headers.set('Authorization', `Bearer ${accessToken}`);

  let response: Response;
  try {
    response = await loggedFetch(url, {
      ...init,
      headers,
      signal: init.signal ?? AbortSignal.timeout(30000)
    }, 'execution');
  } catch {
    throw new ExecutionApiError(
      `Cannot reach the execution backend at ${appConfig.executionApiBaseUrl}. Check that the API is running and the configured endpoint is correct.`,
      null,
      'network'
    );
  }

  if (!response.ok) {
    if (response.status === 401 && accessToken) notifyExecutionUnauthorized();
    const text = await response.text();
    let code: string | undefined;
    try {
      const parsed = JSON.parse(text) as { code?: unknown };
      if (typeof parsed?.code === 'string') code = parsed.code;
    } catch {
      // Non-JSON error bodies are already represented in the message.
    }
    throw new ExecutionApiError(
      `${response.status} ${response.statusText}${text ? `: ${text}` : ''}`,
      response.status,
      code
    );
  }

  if (response.status === 204) return undefined as T;
  const pathName = new URL(url, window.location.origin).pathname;
  if (pathName.endsWith('/health')) return undefined as T;

  const body = await response.json();
  if (body && typeof body === 'object' && 'state' in body) {
    body.state = normalizeLifecycleState((body as { state: unknown }).state);
  }
  return body as T;
}

export function createExecutionApiClient() {
  return {
    checkConnection() {
      return request<void>('/health', { method: 'GET', signal: AbortSignal.timeout(5000) });
    },
    getExecutionAccessMode() {
      return request<ExecutionAccessMode>('/api/v1/execution/access', { method: 'GET' });
    },
    loginExecution(username: string, password: string) {
      return request<ExecutionLoginResponse>('/api/v1/execution/access/login', {
        method: 'POST',
        body: JSON.stringify({ username, password })
      });
    },
    getProfiles() {
      return request<ProfileSummaryResponse[]>('/api/v1/catalog/profiles');
    },
    getSettingsOverview() {
      return request<import('@/types/execution').ExecutionSettingsOverview>('/api/v1/settings');
    },
    getComponents() {
      return request<import('@/types/settings').ComponentSettingSummaryDto[]>('/api/v1/settings/components');
    },
    getComponent(typeName: string) {
      return request<import('@/types/settings').ComponentSettingDto>(`/api/v1/settings/components/${encodeURIComponent(typeName)}`);
    },
    saveComponent(
      typeName: string,
      body: { parameters: import('@/types/settings').SettingParameterDto[]; items: import('@/types/settings').SettingResourceDto[] }
    ) {
      return request<import('@/types/settings').ComponentSettingDto>(`/api/v1/settings/components/${encodeURIComponent(typeName)}`, {
        method: 'PUT',
        body: JSON.stringify(body)
      });
    },
    selectBenchProfile(name: string) {
      return request<import('@/types/execution').ExecutionSettingsOverview>('/api/v1/settings/bench/current', {
        method: 'POST',
        body: JSON.stringify({ name })
      });
    },
    getPlansForProduct(productCode: string) {
      const query = encodeURIComponent(productCode.trim());
      return request<PlanSummaryResponse[]>(`/api/v1/catalog/plans?productCode=${query}`);
    },
    lookupDutInfo(body: DutInfoLookupRequest) {
      return request<DutInfoLookupResponse>('/api/v1/dut-info/lookups', {
        method: 'POST',
        body: JSON.stringify(body)
      });
    },
    createSession() {
      return request<CreateSessionResponse>('/api/v1/sessions', { method: 'POST' });
    },
    getSession(sessionId: string) {
      return request<SessionResponse>(`/api/v1/sessions/${sessionId}`);
    },
    deleteSession(sessionId: string) {
      return request<void>(`/api/v1/sessions/${sessionId}`, { method: 'DELETE', keepalive: true });
    },
    selectProfile(sessionId: string, profileId: string) {
      return request<SessionResponse>(`/api/v1/sessions/${sessionId}/profile/select`, {
        method: 'POST',
        body: JSON.stringify({ profileId })
      });
    },
    selectPlan(sessionId: string, planId: string, sourceUri?: string) {
      return request<SessionResponse>(`/api/v1/sessions/${sessionId}/plan/select`, {
        method: 'POST',
        body: JSON.stringify({ planId, sourceUri })
      });
    },
    startRun(sessionId: string, body: StartRunRequest) {
      return request<StartRunResponse>(`/api/v1/sessions/${sessionId}/runs`, {
        method: 'POST',
        body: JSON.stringify(body)
      });
    },
    abortRun(sessionId: string, runId: string) {
      return request<RunStatusResponse>(`/api/v1/sessions/${sessionId}/runs/${runId}/abort`, { method: 'POST' });
    },
    getRunStatus(sessionId: string, runId: string) {
      return request<RunStatusResponse>(`/api/v1/sessions/${sessionId}/runs/${runId}/status`);
    },
    getRunSnapshot(sessionId: string, runId: string) {
      return request<RunSnapshotResponse>(`/api/v1/sessions/${sessionId}/runs/${runId}/snapshot`);
    },
    getRunResults(sessionId: string, runId: string) {
      return request<RunResultsResponse>(`/api/v1/sessions/${sessionId}/runs/${runId}/results`);
    },
    getRunLogs(sessionId: string, runId: string) {
      return request<RunLogsResponse>(`/api/v1/sessions/${sessionId}/runs/${runId}/logs`);
    }
  };
}

export type ExecutionApiClient = ReturnType<typeof createExecutionApiClient>;
export type { ExecutionLifecycleState };
