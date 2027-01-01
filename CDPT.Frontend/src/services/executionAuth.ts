/**
 * Browser-side access state for the Execution API.
 *
 * Remote access uses a short-lived JWT kept in sessionStorage (per browser tab).
 * LocalTrusted access keeps only the page's in-memory session capability.
 */
const TOKEN_KEY = 'cdpt.execution.access.v1';

export interface ExecutionAccessToken {
  token: string;
  username: string;
  expiresAt: string;
}

let accessToken = '';
let unauthorizedHandler: (() => void) | null = null;

function storage(): Storage | null {
  try {
    return typeof sessionStorage === 'undefined' ? null : sessionStorage;
  } catch {
    return null;
  }
}

export function getExecutionAccessToken() {
  return accessToken;
}

/** Install a token obtained from the Execution access login endpoint. */
export function storeExecutionAccess(access: ExecutionAccessToken) {
  accessToken = access.token;
  storage()?.setItem(TOKEN_KEY, JSON.stringify(access));
}

/** Install the per-session capability used in LocalTrusted mode without persisting it as a JWT. */
export function setLocalExecutionAccessToken(token: string) {
  accessToken = token;
}

export function clearExecutionAccess() {
  accessToken = '';
  storage()?.removeItem(TOKEN_KEY);
}

/** Restore a non-expired per-tab login after a same-tab refresh. */
export function restoreExecutionAccess(): boolean {
  const raw = storage()?.getItem(TOKEN_KEY);
  if (!raw) return false;
  try {
    const saved = JSON.parse(raw) as Partial<ExecutionAccessToken>;
    const expiresAt = Date.parse(saved.expiresAt ?? '');
    if (!saved.token || !saved.username || !Number.isFinite(expiresAt) || expiresAt <= Date.now() + 5000) {
      clearExecutionAccess();
      return false;
    }
    accessToken = saved.token;
    return true;
  } catch {
    clearExecutionAccess();
    return false;
  }
}

export function setExecutionUnauthorizedHandler(handler: (() => void) | null) {
  unauthorizedHandler = handler;
}

export function notifyExecutionUnauthorized() {
  const handler = unauthorizedHandler;
  if (!handler) return;
  clearExecutionAccess();
  handler();
}
