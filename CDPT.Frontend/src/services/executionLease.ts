import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { appConfig } from '@/config';
import { getExecutionAccessToken } from './executionAuth';

interface LeaseClaimResponse {
  accepted: boolean;
  reason?: string | null;
  generation: number;
  gracePeriodSeconds: number;
  serverTime: string;
}

export interface ExecutionLeaseOptions {
  onStateChanged?: (state: 'connected' | 'disconnected' | 'reconnecting') => void;
  onRejected?: (reason: string) => void;
}

/** Owns the page's lifetime lease. Closing/reloading the page closes this socket;
 * the API keeps the session for a short grace period so a reload can reclaim it. */
export function createExecutionLease(sessionId: string, ownerToken: string, options: ExecutionLeaseOptions = {}) {
  const baseUrl = appConfig.executionApiBaseUrl.replace(/\/$/, '');
  let connection: HubConnection | null = null;

  async function claim() {
    if (!connection) throw new Error('Execution lease is not connected.');
    const result = await connection.invoke<LeaseClaimResponse>('ClaimLease', sessionId, ownerToken);
    if (!result?.accepted) {
      const reason = result?.reason || 'lease_rejected';
      const error = new Error(`Execution page ownership was rejected (${reason}). Reload the page to start a new session.`);
      options.onRejected?.(reason);
      throw error;
    }
  }

  function ensureConnection() {
    if (connection) return connection;
    const client = new HubConnectionBuilder()
      .withUrl(`${baseUrl}/hubs/execution`, { accessTokenFactory: () => getExecutionAccessToken() })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    client.onreconnecting(() => options.onStateChanged?.('reconnecting'));
    client.onreconnected(() => {
      void claim()
        .then(() => options.onStateChanged?.('connected'))
        .catch(() => options.onStateChanged?.('disconnected'));
    });
    client.onclose(() => options.onStateChanged?.('disconnected'));
    connection = client;
    return client;
  }

  async function connect() {
    const client = ensureConnection();
    if (client.state === HubConnectionState.Disconnected) await client.start();
    await claim();
    options.onStateChanged?.('connected');
  }

  async function disconnect() {
    const client = connection;
    connection = null;
    if (client) await client.stop().catch(() => undefined);
    options.onStateChanged?.('disconnected');
  }

  return { connect, disconnect, claim };
}
