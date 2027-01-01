import type { AuthoringEvent, AuthoringEventsResponse } from '../types/authoring';

export interface DebugPollTimer {
  set(callback: () => void, delayMs: number): unknown;
  clear(handle: unknown): void;
}

const browserTimer: DebugPollTimer = {
  set: (callback, delayMs) => setTimeout(callback, delayMs),
  clear: (handle) => clearTimeout(handle as ReturnType<typeof setTimeout>)
};

export interface DebugEventPollerOptions {
  fetchPage(sessionId: string, afterSequence: number): Promise<AuthoringEventsResponse>;
  applySnapshot(page: AuthoringEventsResponse): void;
  applyEvent(event: AuthoringEvent): void;
  onError(reason: unknown): void | Promise<void>;
  getDebugState(): string;
  intervalMs?: number;
  terminalStates?: readonly string[];
  timer?: DebugPollTimer;
}

export const DEBUG_TERMINAL_STATES = ['completed', 'failed', 'aborted', 'terminated'] as const;

/**
 * Polls debug events strictly one request at a time. A request is only allowed to change
 * state while it still belongs to the active generation and session, and event sequences
 * can only move the cursor forward. Stopping or restarting therefore makes every in-flight
 * response stale, even when it resolves after the new run has started.
 */
export class DebugEventPoller {
  private readonly options: DebugEventPollerOptions;
  private readonly intervalMs: number;
  private readonly terminalStates: readonly string[];
  private readonly timer: DebugPollTimer;
  private generation = 0;
  private timerHandle: unknown = null;
  private activeSessionId = '';
  private cursor = 0;

  constructor(options: DebugEventPollerOptions) {
    this.options = options;
    this.intervalMs = options.intervalMs ?? 500;
    this.terminalStates = options.terminalStates ?? DEBUG_TERMINAL_STATES;
    this.timer = options.timer ?? browserTimer;
  }

  get lastSequence(): number {
    return this.cursor;
  }

  start(sessionId: string): void {
    this.stop();
    this.cursor = 0;
    this.activeSessionId = sessionId;
    if (!sessionId) return;
    const generation = this.generation;
    void this.poll(generation);
  }

  stop(): void {
    this.generation += 1;
    this.activeSessionId = '';
    if (this.timerHandle !== null) {
      this.timer.clear(this.timerHandle);
      this.timerHandle = null;
    }
  }

  private isCurrent(generation: number, sessionId: string): boolean {
    return generation === this.generation && sessionId === this.activeSessionId;
  }

  private async poll(generation: number): Promise<void> {
    const sessionId = this.activeSessionId;
    if (!sessionId || !this.isCurrent(generation, sessionId)) return;
    try {
      const page = await this.options.fetchPage(sessionId, this.cursor);
      if (!this.isCurrent(generation, sessionId)) return;
      this.options.applySnapshot(page);
      const events = [...page.events].sort((left, right) => left.sequence - right.sequence);
      for (const event of events) {
        if (event.sequence <= this.cursor) continue;
        this.options.applyEvent(event);
        this.cursor = event.sequence;
      }
      this.cursor = Math.max(this.cursor, page.lastSequence);
      if (this.terminalStates.includes(this.options.getDebugState())) {
        this.stop();
        return;
      }
      if (!this.isCurrent(generation, sessionId)) return;
      this.timerHandle = this.timer.set(() => {
        this.timerHandle = null;
        if (!this.isCurrent(generation, sessionId)) return;
        void this.poll(generation);
      }, this.intervalMs);
    } catch (reason) {
      if (!this.isCurrent(generation, sessionId)) return;
      this.stop();
      try {
        await this.options.onError(reason);
      } catch {
        // Error reporting must not turn a stopped poller into an unhandled rejection.
      }
    }
  }
}
