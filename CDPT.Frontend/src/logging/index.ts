import pino, { type Logger } from 'pino';
import type { App } from 'vue';
import { appConfig } from '@/config';
import { appendLogLine, type LogCategory, type LogStream } from './logStore';

export interface ApiLogEntry {
  method: string;
  url: string;
  status?: number;
  durationMs: number;
  requestId?: string;
  error?: string;
}

export interface UiOperation {
  action: string;
  [key: string]: unknown;
}

function safeJson(value: unknown): string {
  try {
    return JSON.stringify(value);
  } catch {
    return JSON.stringify({ level: 'error', message: 'unserializable log event' });
  }
}

function currentCategory(): LogCategory {
  if (typeof window === 'undefined') return 'execution';
  return window.location.pathname.startsWith('/development') ? 'development' : 'execution';
}

function writeTo(category: LogCategory, stream: LogStream) {
  return (event: unknown) => {
    appendLogLine(category, stream, safeJson(event));
  };
}

function makeLogger(category: LogCategory, stream: LogStream, level: string) {
  return pino({
    level,
    base: { category, stream },
    timestamp: pino.stdTimeFunctions.isoTime,
    browser: {
      asObject: true,
      write: writeTo(category, stream)
    }
  });
}

const operationLoggers: Record<LogCategory, Logger> = {
  execution: makeLogger('execution', 'operation', 'info'),
  development: makeLogger('development', 'operation', 'info')
};
const apiLoggers: Record<LogCategory, Logger> = {
  execution: makeLogger('execution', 'api', 'info'),
  development: makeLogger('development', 'api', 'info')
};
const exceptionLoggers: Record<LogCategory, Logger> = {
  execution: makeLogger('execution', 'exception', 'error'),
  development: makeLogger('development', 'exception', 'error')
};
const debugLoggers: Record<LogCategory, Logger> = {
  execution: makeLogger('execution', 'debug', appConfig.debugLogging ? 'debug' : 'silent'),
  development: makeLogger('development', 'debug', appConfig.debugLogging ? 'debug' : 'silent')
};

export function logOperation(action: string, details: Record<string, unknown> = {}) {
  const category = currentCategory();
  operationLoggers[category].info({ action, ...details }, action);
  logDebug('operation', { action, ...details }, category);
}

export function logApiRequest(entry: ApiLogEntry, category: LogCategory = currentCategory()) {
  const message = `${entry.method} ${entry.url}`;
  if (entry.error || (entry.status ?? 0) >= 400) {
    apiLoggers[category].error({ ...entry, message }, message);
  } else {
    apiLoggers[category].info({ ...entry, message }, message);
  }
}

export function logException(
  error: unknown,
  source: string,
  details: Record<string, unknown> = {},
  category: LogCategory = currentCategory()
) {
  const normalized = error instanceof Error
    ? { name: error.name, message: error.message, stack: error.stack }
    : { message: String(error) };
  exceptionLoggers[category].error({ source, ...details, error: normalized }, source);
}

export function logDebug(message: string, details: Record<string, unknown> = {}, category: LogCategory = currentCategory()) {
  debugLoggers[category].debug({ ...details, message }, message);
}

/** Reserved interface for shipping browser logs to a server/database. Disabled by default. */
export interface LogUploader {
  enabled: boolean;
  upload(category: LogCategory, stream: LogStream, lines: string[]): Promise<{ uploaded: number; skipped: boolean }>;
}

export const logUploader: LogUploader = {
  enabled: false,
  async upload() {
    return { uploaded: 0, skipped: true };
  }
};

export function installGlobalOperationLogging() {
  document.addEventListener('click', (event) => {
    const element = (event.target as HTMLElement | null)?.closest('button, a, [role="button"], [role="option"], [role="tab"]');
    if (!element) return;
    const label = (element.getAttribute('aria-label') || element.textContent || '').trim().replace(/\s+/g, ' ').slice(0, 120);
    if (!label) return;
    logOperation('ui.click', { label, route: window.location.pathname });
  }, { capture: true });
}

export function installGlobalErrorLogging(app: App) {
  app.config.errorHandler = (error, _instance, info) => {
    logException(error, 'vue', { info });
  };
  window.addEventListener('error', (event) => {
    logException(event.error ?? event.message, 'window.error', {
      filename: event.filename,
      lineno: event.lineno,
      colno: event.colno
    });
  });
  window.addEventListener('unhandledrejection', (event) => {
    logException(event.reason, 'unhandledrejection');
  });
  logOperation('frontend.start', { mode: appConfig.appMode });
}

export type { LogCategory, LogStream };
