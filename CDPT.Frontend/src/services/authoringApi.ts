import { appConfig } from '@/config';
import { loggedFetch } from '@/logging/http';
import type { ApplyStepParameter } from '@/utils/stepApply';
import type {
  AuthoringAvailableOutput,
  AuthoringDebugStatus,
  AuthoringEvent,
  AuthoringEventsResponse,
  AuthoringInputOutputDocument,
  AuthoringParameterInfo,
  AuthoringPlanDocument,
  AuthoringPlanFile,
  AuthoringPluginDescriptor,
  AuthoringProfileDocument,
  AuthoringProfileSummary,
  AuthoringSessionResponse,
  AuthoringStepXmlResponse,
  ResourceKind
} from '@/types/authoring';
import type {
  BenchProfileDto,
  ComponentSettingDto,
  ComponentSettingSummaryDto,
  SettingPluginTypeDto,
  SettingResourceDto,
  SettingsOverviewDto
} from '@/types/settings';

const TOKEN_KEY = 'cdpt.authoring.token';
const baseUrl = appConfig.authoringApiBaseUrl.replace(/\/$/, '');

export function getAuthoringToken(): string {
  return sessionStorage.getItem(TOKEN_KEY) ?? '';
}

export function setAuthoringToken(token: string) {
  if (token) sessionStorage.setItem(TOKEN_KEY, token);
  else sessionStorage.removeItem(TOKEN_KEY);
}

export class AuthoringApiError extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  const token = getAuthoringToken();
  if (token) headers.set('Authorization', `Bearer ${token}`);
  if (init.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');

  let response: Response;
  try {
    response = await loggedFetch(`${baseUrl}${path}`, {
      ...init,
      headers,
      signal: init.signal ?? AbortSignal.timeout(30000)
    }, 'authoring');
  } catch {
    throw new AuthoringApiError(0, `Cannot reach the authoring backend at ${baseUrl}.`);
  }

  if (response.status === 401) throw new AuthoringApiError(401, 'Login required or session expired.');
  if (!response.ok) {
    const text = await response.text();
    throw new AuthoringApiError(response.status, `${response.status} ${response.statusText}${text ? `: ${text}` : ''}`);
  }

  if (response.status === 204) return undefined as T;
  const body = await response.json();
  return body as T;
}

export const authoringApi = {
  login(username: string, password: string) {
    return request<{ token: string; username: string; expiresAt: string }>('/api/v1/auth/login', {
      method: 'POST',
      body: JSON.stringify({ username, password })
    });
  },
  createSession() {
    return request<AuthoringSessionResponse>('/api/v1/authoring/sessions', { method: 'POST' });
  },
  deleteSession(sessionId: string) {
    return request<void>(`/api/v1/authoring/sessions/${sessionId}`, { method: 'DELETE' });
  },
  getSettingsOverview() {
    return request<SettingsOverviewDto>('/api/v1/authoring/settings');
  },
  selectSessionProfile(sessionId: string, profileName: string) {
    return request<void>(`/api/v1/authoring/sessions/${sessionId}/profile`, {
      method: 'POST',
      body: JSON.stringify({ name: profileName })
    });
  },
  getBenchProfile(profileName: string) {
    return request<BenchProfileDto>(`/api/v1/authoring/settings/bench/${encodeURIComponent(profileName)}`);
  },
  saveBenchProfile(profileName: string, body: { instruments: SettingResourceDto[]; duts: SettingResourceDto[]; connections: SettingResourceDto[] }) {
    return request<BenchProfileDto>(`/api/v1/authoring/settings/bench/${encodeURIComponent(profileName)}`, {
      method: 'PUT',
      body: JSON.stringify(body)
    });
  },
  createBenchProfile(name: string) {
    return request<BenchProfileDto>('/api/v1/authoring/settings/bench', {
      method: 'POST',
      body: JSON.stringify({ name })
    });
  },
  deleteBenchProfile(name: string) {
    return request<void>(`/api/v1/authoring/settings/bench/${encodeURIComponent(name)}`, { method: 'DELETE' });
  },
  selectBenchProfile(name: string) {
    return request<SettingsOverviewDto>('/api/v1/authoring/settings/bench/current', {
      method: 'POST',
      body: JSON.stringify({ name })
    });
  },
  getComponents() {
    return request<ComponentSettingSummaryDto[]>('/api/v1/authoring/settings/components');
  },
  getComponent(typeName: string) {
    return request<ComponentSettingDto>(`/api/v1/authoring/settings/components/${encodeURIComponent(typeName)}`);
  },
  getAvailableComponents() {
    return request<ComponentSettingSummaryDto[]>('/api/v1/authoring/settings/components/available');
  },
  createComponent(typeName: string) {
    return request<ComponentSettingDto>('/api/v1/authoring/settings/components', {
      method: 'POST',
      body: JSON.stringify({ typeName })
    });
  },
  saveComponent(typeName: string, body: { parameters: ComponentSettingDto['parameters']; items: SettingResourceDto[] }) {
    return request<ComponentSettingDto>(`/api/v1/authoring/settings/components/${encodeURIComponent(typeName)}`, {
      method: 'PUT',
      body: JSON.stringify(body)
    });
  },
  getSettingResourceTypes(kind: 'instrument' | 'dut' | 'connection' | 'resultListener') {
    return request<SettingPluginTypeDto[]>(`/api/v1/authoring/settings/resource-types?kind=${kind}`);
  },
  listFiles(path?: string) {
    const query = path ? `?path=${encodeURIComponent(path)}` : '';
    return request<import('@/types/authoring').AuthoringFileEntry[]>(`/api/v1/authoring/files${query}`);
  },
  validateFile(path: string) {
    return request<import('@/types/authoring').AuthoringFileValidation>(
      `/api/v1/authoring/files/validate?path=${encodeURIComponent(path)}`);
  },
  getStepTypes(sessionId: string) {
    return request<AuthoringPluginDescriptor[]>(`/api/v1/authoring/sessions/${sessionId}/step-types`);
  },
  getResourceTypes(sessionId: string, kind: ResourceKind) {
    return request<AuthoringPluginDescriptor[]>(`/api/v1/authoring/sessions/${sessionId}/resource-types?kind=${kind}`);
  },
  listPlans() {
    return request<AuthoringPlanFile[]>('/api/v1/authoring/plans');
  },
  newPlan(sessionId: string, fileName: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plans/new`, {
      method: 'POST',
      body: JSON.stringify({ fileName })
    });
  },
  openPlan(sessionId: string, fileName: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plans/open`, {
      method: 'POST',
      body: JSON.stringify({ fileName })
    });
  },
  savePlan(sessionId: string, fileName: string, saveAs = false) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plans/save`, {
      method: 'POST',
      body: JSON.stringify({ fileName, saveAs })
    });
  },
  addStep(sessionId: string, typeName: string, name?: string, parentStepId?: string, afterStepId?: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps`, {
      method: 'POST',
      body: JSON.stringify({ typeName, name, parentStepId, afterStepId })
    });
  },
  getStepXml(sessionId: string, stepId: string) {
    return request<AuthoringStepXmlResponse>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}/xml`);
  },
  pasteStep(sessionId: string, xml: string, afterStepId?: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/paste`, {
      method: 'POST',
      body: JSON.stringify({ xml, afterStepId })
    });
  },
  removeStep(sessionId: string, stepId: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}`, { method: 'DELETE' });
  },
  updateStep(sessionId: string, stepId: string, patch: { name?: string; enabled?: boolean }) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}`, {
      method: 'PATCH',
      body: JSON.stringify(patch)
    });
  },
  moveStep(sessionId: string, stepId: string, direction: 'up' | 'down') {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}/move`, {
      method: 'POST',
      body: JSON.stringify({ direction })
    });
  },
  moveStepTo(sessionId: string, stepId: string, targetStepId: string, position: 'before' | 'after' | 'child') {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}/move-to`, {
      method: 'POST',
      body: JSON.stringify({ targetStepId, position })
    });
  },
  setParameter(sessionId: string, stepId: string, parameter: string, value: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}/parameters/${encodeURIComponent(parameter)}`, {
      method: 'PUT',
      body: JSON.stringify({ parameter, value })
    });
  },
  listParameters(sessionId: string) {
    return request<AuthoringParameterInfo[]>(`/api/v1/authoring/sessions/${sessionId}/plan/parameters`);
  },
  createParameter(sessionId: string, stepId: string, member: string, scopeStepId: string | null, name: string | null) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/parameters`, {
      method: 'POST',
      body: JSON.stringify({ stepId, member, scopeStepId, name })
    });
  },
  updateParameter(sessionId: string, scopeStepId: string | null, name: string, value: string | null) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/parameters`, {
      method: 'PUT',
      body: JSON.stringify({ scopeStepId, name, value })
    });
  },
  deleteParameter(sessionId: string, scopeStepId: string | null, name: string) {
    const query = new URLSearchParams({ name });
    if (scopeStepId) query.set('scopeStepId', scopeStepId);
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/parameters?${query.toString()}`, {
      method: 'DELETE'
    });
  },
  unbindParameter(sessionId: string, scopeStepId: string | null, name: string, stepId: string, member: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/parameters/unbind`, {
      method: 'POST',
      body: JSON.stringify({ scopeStepId, name, stepId, member })
    });
  },
  getInputOutput(sessionId: string) {
    return request<AuthoringInputOutputDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/input-output`);
  },
  getAvailableOutputs(sessionId: string, stepId: string, member: string) {
    const query = new URLSearchParams({ stepId, member });
    return request<AuthoringAvailableOutput[]>(`/api/v1/authoring/sessions/${sessionId}/plan/input-output/available?${query.toString()}`);
  },
  assignInputOutput(sessionId: string, inputStepId: string, inputMember: string, outputStepId: string, outputMember: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/input-output/assign`, {
      method: 'POST',
      body: JSON.stringify({ inputStepId, inputMember, outputStepId, outputMember })
    });
  },
  unassignInputOutput(sessionId: string, inputStepId: string, inputMember: string) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/input-output/unassign`, {
      method: 'POST',
      body: JSON.stringify({ inputStepId, inputMember })
    });
  },
  setInputReference(sessionId: string, stepId: string, member: string, sourceStepId: string | null, sourceMember: string | null) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/input-output/input-reference`, {
      method: 'POST',
      body: JSON.stringify({ stepId, member, sourceStepId, sourceMember })
    });
  },
  applyStep(
    sessionId: string,
    stepId: string,
    name: string,
    enabled: boolean,
    parameters: ApplyStepParameter[]
  ) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}/apply`, {
      method: 'PUT',
      body: JSON.stringify({ name, enabled, parameters })
    });
  },
  getMultiAnnotations(sessionId: string, stepIds: string[]) {
    return request<import('@/types/authoring').AuthoringAnnotationNode[]>(`/api/v1/authoring/sessions/${sessionId}/plan/annotations/multi`, {
      method: 'POST',
      body: JSON.stringify({ stepIds })
    });
  },
  setMultiAnnotation(sessionId: string, stepIds: string[], member: string, value: string | null, values?: string[] | null) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/annotations/multi`, {
      method: 'PUT',
      body: JSON.stringify({ stepIds, member, value, values })
    });
  },
  setAnnotation(
    sessionId: string,
    stepId: string,
    member: string,
    value: string | null,
    isEnabled?: boolean | null,
    operation?: string | null,
    index?: number | null,
    column?: string | null,
    menuIndex?: number | null,
    nestedMember?: string | null,
    compact = false,
    values?: string[] | null
  ) {
    return request<AuthoringPlanDocument>(`/api/v1/authoring/sessions/${sessionId}/plan/steps/${stepId}/annotations`, {
      method: 'PUT',
      body: JSON.stringify({ member, value, isEnabled, operation, index, column, menuIndex, nestedMember, compact, values })
    });
  },
  listProfiles() {
    return request<AuthoringProfileSummary[]>('/api/v1/authoring/profiles');
  },
  getProfile(profileId: string) {
    return request<AuthoringProfileDocument>(`/api/v1/authoring/profiles/${encodeURIComponent(profileId)}`);
  },
  saveProfile(profileId: string, document: AuthoringProfileDocument) {
    return request<AuthoringProfileDocument>(`/api/v1/authoring/profiles/${encodeURIComponent(profileId)}`, {
      method: 'PUT',
      body: JSON.stringify(document)
    });
  },
  createProfile(name: string) {
    return request<AuthoringProfileDocument>('/api/v1/authoring/profiles', {
      method: 'POST',
      body: JSON.stringify({ name, version: '1.0', settingsJson: null })
    });
  },
  startDebug(
    sessionId: string,
    body: { fileName: string; profileId?: string; breakpoints: string[]; mode: 'run' | 'single'; stepId?: string }
  ) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/start`, {
      method: 'POST',
      body: JSON.stringify(body)
    });
  },
  pauseDebug(sessionId: string) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/pause`, { method: 'POST' });
  },
  setDebugBreakpoints(sessionId: string, breakpoints: string[]) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/breakpoints`, {
      method: 'POST',
      body: JSON.stringify({ breakpoints })
    });
  },
  resumeDebug(sessionId: string) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/resume`, { method: 'POST' });
  },
  stepDebug(sessionId: string) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/step`, { method: 'POST' });
  },
  jumpDebug(sessionId: string, stepId: string) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/jump`, {
      method: 'POST',
      body: JSON.stringify({ stepId })
    });
  },
  abortDebug(sessionId: string) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/abort`, { method: 'POST' });
  },
  debugStatus(sessionId: string) {
    return request<AuthoringDebugStatus>(`/api/v1/authoring/sessions/${sessionId}/debug/status`);
  },
  events(sessionId: string, after: number) {
    return request<AuthoringEventsResponse>(`/api/v1/authoring/sessions/${sessionId}/events?after=${after}`);
  }
};

export type { AuthoringEvent };
