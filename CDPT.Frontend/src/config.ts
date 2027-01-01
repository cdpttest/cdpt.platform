/**
 * Deployment configuration for the CDPT UI.
 * Execution and Authoring endpoints are fixed here (or via VITE_* at build time) and are not
 * editable in the operator Settings dialog.
 */
const requestedMode = (import.meta.env.VITE_APP_MODE as string | undefined)?.trim().toLowerCase();
export type AppMode = 'multi' | 'production' | 'development';
const appMode: AppMode = requestedMode === 'production' || requestedMode === 'development'
  ? requestedMode
  : 'multi';
const productionMode = appMode === 'production';
const developmentEnabled = appMode === 'multi' || appMode === 'development';
const executionEnabled = appMode === 'multi' || appMode === 'production';

export const appConfig = {
  executionApiBaseUrl: (import.meta.env.VITE_EXECUTION_API_BASE_URL as string | undefined)?.trim() || '/execution-api',
  authoringApiBaseUrl: (import.meta.env.VITE_AUTHORING_API_BASE_URL as string | undefined)?.trim() || '/authoring-api',
  productionMode,
  executionEnabled,
  developmentEnabled,
  multiMode: appMode === 'multi',
  appMode,
  defaultRoute: executionEnabled ? '/execution' : '/development',
  debugLogging: appMode !== 'production',
  connectionAttempts: 3,
  connectionRetryDelayMs: 800
} as const;
