import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { appConfig } from '@/config';
import { getExecutionAccessToken } from './executionAuth';
import type { ExecutionEventBatch, ExecutionEventEnvelope, ExecutionStream } from '@/types/backend';

const STREAMS: { stream: ExecutionStream; path: string }[] = [
  { stream: 'Control', path: '/hubs/execution/events' },
  { stream: 'Results', path: '/hubs/execution/results' },
  { stream: 'Logs', path: '/hubs/execution/logs' }
];

export interface RealtimeOptions {
  onBatch: (batch: ExecutionEventBatch) => void;
  onStateChanged?: (state: string) => void;
}

function normalizeEnvelope(eventType: string, envelope: unknown): ExecutionEventEnvelope {
  const candidate = envelope as Partial<ExecutionEventEnvelope> | undefined;
  return {
    eventType: candidate?.eventType ?? eventType,
    sessionId: candidate?.sessionId ?? '',
    runId: candidate?.runId ?? null,
    timestamp: candidate?.timestamp ?? new Date().toISOString(),
    payload: (candidate?.payload as Record<string, unknown>) ?? {},
    sequence: candidate?.sequence
  };
}

function normalizeBatch(stream: ExecutionStream, batch: unknown): ExecutionEventBatch {
  const candidate = batch as Partial<ExecutionEventBatch> | undefined;
  const events = Array.isArray(candidate?.events)
    ? candidate.events.map((event) => normalizeEnvelope(event.eventType, event))
    : [];
  return {
    stream,
    startSequence: candidate?.startSequence ?? 0,
    endSequence: candidate?.endSequence ?? 0,
    events,
    dropped: candidate?.dropped ?? 0
  };
}

export function createExecutionRealtime(options: RealtimeOptions, sessionId: string) {
  const baseUrl = appConfig.executionApiBaseUrl.replace(/\/$/, '');
  const connections: HubConnection[] = [];
  let joinedRunId = '';

  async function joinConnection(connection: HubConnection) {
    await connection.invoke('JoinSession', sessionId);
    if (joinedRunId) await connection.invoke('JoinRun', joinedRunId);
  }

  async function connect() {
    if (connections.length) {
      for (const connection of connections) {
        if (connection.state === HubConnectionState.Disconnected) await connection.start();
      }
      for (const connection of connections) await joinConnection(connection);
      return;
    }

    for (const { stream, path } of STREAMS) {
      const connection = new HubConnectionBuilder()
        .withUrl(`${baseUrl}${path}`, {
          accessTokenFactory: () => getExecutionAccessToken(),
          headers: { 'X-CDPT-Local-Request': '1' }
        })
        .withAutomaticReconnect()
        .configureLogging(LogLevel.Warning)
        .build();

      connection.onreconnecting(() => options.onStateChanged?.('reconnecting'));
      connection.onreconnected(() => {
        void joinConnection(connection).then(() => options.onStateChanged?.('connected'));
      });
      connection.onclose(() => options.onStateChanged?.('disconnected'));
      connection.on('ExecutionBatch', (batch: unknown) => options.onBatch(normalizeBatch(stream, batch)));
      // RunCompleted and errors are also published as single high-priority events.
      connection.on('ExecutionEvent', (envelope: unknown) => {
        const normalized = normalizeEnvelope('', envelope);
        options.onBatch({
          stream,
          startSequence: normalized.sequence ?? 0,
          endSequence: normalized.sequence ?? 0,
          events: [normalized]
        });
      });

      connections.push(connection);
      await connection.start();
      await joinConnection(connection);
    }

    options.onStateChanged?.('connected');
  }

  async function joinRun(runId: string) {
    joinedRunId = runId;
    for (const connection of connections) {
      if (connection.state === HubConnectionState.Connected) await connection.invoke('JoinRun', runId);
    }
  }

  async function disconnect() {
    for (const connection of connections) {
      await connection.stop().catch(() => undefined);
    }
    connections.length = 0;
    options.onStateChanged?.('disconnected');
  }

  return { connect, disconnect, joinRun };
}
