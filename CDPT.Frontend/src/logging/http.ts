import { logApiRequest, logDebug } from './index';
import type { LogCategory } from './logStore';

export type ApiKind = 'execution' | 'authoring';

/**
 * Fetch wrapper that records request/response metadata without logging bodies or credentials.
 * Correlation IDs are read from the API response/request headers when available.
 */
export async function loggedFetch(
  url: string,
  init: RequestInit,
  kind: ApiKind
): Promise<Response> {
  const started = performance.now();
  const method = init.method ?? 'GET';
  const requestId = new Headers(init.headers).get('X-Correlation-Id') ?? undefined;
  const category: LogCategory = kind === 'authoring' ? 'development' : 'execution';
  logDebug('http.request', { kind, method, url: sanitizeUrl(url) }, category);
  try {
    const response = await fetch(url, init);
    logDebug('http.response', { kind, method, url: sanitizeUrl(url), status: response.status, durationMs: Math.round(performance.now() - started) }, category);
    logApiRequest({
      method,
      url: sanitizeUrl(url),
      status: response.status,
      durationMs: Math.round(performance.now() - started),
      requestId: response.headers.get('X-Correlation-Id') ?? requestId
    }, category);
    return response;
  } catch (error) {
    logApiRequest({
      method,
      url: sanitizeUrl(url),
      durationMs: Math.round(performance.now() - started),
      requestId,
      error: error instanceof Error ? error.message : String(error)
    }, category);
    throw error;
  }
}

function sanitizeUrl(url: string): string {
  try {
    const parsed = new URL(url, window.location.origin);
    return `${parsed.pathname}${parsed.search}`;
  } catch {
    return url;
  }
}
