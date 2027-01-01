/**
 * A response from the Execution API (or a transport failure).
 *
 * Starting a run is the one execution call that has a meaningful retry key.
 * Keep the HTTP status on the error so callers can distinguish an
 * ambiguous request (the run may already exist) from an authoritative
 * rejection. The existing message format is preserved for UI consumers.
 */
export class ExecutionApiError extends Error {
  readonly status: number | null;
  readonly code?: string;

  constructor(message: string, status: number | null, code?: string) {
    super(message);
    this.name = 'ExecutionApiError';
    this.status = status;
    this.code = code;
  }

  get transient(): boolean {
    return this.status === null || this.status >= 500 || this.status === 408 || this.status === 429;
  }
}

/**
 * Transport failures, timeouts, throttling and server errors leave the
 * outcome of a mutation unknown. Business/conflict responses are final.
 * Unknown exceptions are treated as transient so callers never discard a
 * possibly accepted start intent because of an unexpected client error.
 */
export function isTransientExecutionError(error: unknown): boolean {
  return !(error instanceof ExecutionApiError) || error.transient;
}

/**
 * A RemoteAuthenticated 401 is already handled by returning to the compact
 * login card. Do not also retain or announce the raw API response as a run error.
 * LocalTrusted never authenticates with a JWT, so any error there stays visible.
 */
export function isRemoteAuthenticationFailure(error: unknown, accessMode: string): boolean {
  return accessMode === 'RemoteAuthenticated'
    && error instanceof ExecutionApiError
    && error.status === 401;
}

/**
 * A RemoteAuthenticated session can be gone (404) or belong to another signed-in
 * identity (403). Neither response can ever be resumed by this tab: discard the
 * stale recovery record and let the current identity create a fresh session.
 */
export function isUnrecoverableExecutionSession(error: unknown, accessMode: string): boolean {
  return error instanceof ExecutionApiError && (
    error.status === 404
    || (accessMode === 'RemoteAuthenticated' && error.status === 403)
  );
}

/** A 403 during Remote bootstrap means this signed-in identity cannot operate. */
export function isRemoteAuthorizationFailure(error: unknown, accessMode: string): boolean {
  return accessMode === 'RemoteAuthenticated'
    && error instanceof ExecutionApiError
    && error.status === 403;
}
