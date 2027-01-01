import test from 'node:test';
import assert from 'node:assert/strict';
import { DEBUG_TERMINAL_STATES, DebugEventPoller, type DebugPollTimer } from '../../src/utils/debugEventPoller.ts';
import type { AuthoringEvent, AuthoringEventsResponse } from '../../src/types/authoring.ts';

class ManualTimer implements DebugPollTimer {
  private readonly entries = new Map<number, { callback: () => void; delayMs: number }>();
  private nextId = 1;

  get size(): number {
    return this.entries.size;
  }

  get nextDelay(): number | undefined {
    return this.entries.values().next().value?.delayMs;
  }

  set(callback: () => void, delayMs: number): unknown {
    const id = this.nextId++;
    this.entries.set(id, { callback, delayMs });
    return id;
  }

  clear(handle: unknown): void {
    this.entries.delete(handle as number);
  }

  fireNext(): void {
    const first = this.entries.entries().next().value;
    assert.ok(first, 'expected a scheduled poll');
    this.entries.delete(first[0]);
    first[1].callback();
  }
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason: unknown) => void;
  const promise = new Promise<T>((onResolve, onReject) => {
    resolve = onResolve;
    reject = onReject;
  });
  return { promise, resolve, reject };
}

function event(sequence: number, type = 'log'): AuthoringEvent {
  return { sequence, type, payloadJson: '{}', timestamp: '2026-12-20T00:00:00Z' };
}

function page(events: AuthoringEvent[], lastSequence: number, debugState = 'running'): AuthoringEventsResponse {
  return { sessionId: 'session-a', events, lastSequence, debugState, currentStepId: null };
}

function flush(): Promise<void> {
  return new Promise((resolve) => setImmediate(resolve));
}

test('a delayed debug-event request is never overlapped and the next poll starts only after it settles', async () => {
  const timer = new ManualTimer();
  const requests: [string, number][] = [];
  const applied: number[] = [];
  const pending: Array<ReturnType<typeof deferred<AuthoringEventsResponse>>> = [];
  let state = 'idle';
  const poller = new DebugEventPoller({
    fetchPage: (sessionId, afterSequence) => {
      requests.push([sessionId, afterSequence]);
      const request = deferred<AuthoringEventsResponse>();
      pending.push(request);
      return request.promise;
    },
    applySnapshot: (snapshot) => { state = snapshot.debugState; },
    applyEvent: (item) => { applied.push(item.sequence); },
    onError: () => assert.fail('no error expected'),
    getDebugState: () => state,
    intervalMs: 500,
    timer
  });

  poller.start('session-a');
  assert.deepEqual(requests, [['session-a', 0]]);
  assert.equal(timer.size, 0, 'no timer should be scheduled while the request is in flight');

  pending[0].resolve(page([event(1)], 1));
  await flush();
  assert.deepEqual(applied, [1]);
  assert.equal(timer.size, 1);
  assert.equal(timer.nextDelay, 500);
  assert.equal(requests.length, 1, 'settling the first response must not issue a second request early');

  timer.fireNext();
  assert.deepEqual(requests, [['session-a', 0], ['session-a', 1]]);
  assert.equal(timer.size, 0);

  pending[1].resolve(page([], 1));
  await flush();
  assert.equal(timer.size, 1);
  assert.equal(requests.length, 2);
  poller.stop();
  assert.equal(timer.size, 0);
});

test('out-of-order and duplicate event sequences are applied once and the cursor only moves forward', async () => {
  const timer = new ManualTimer();
  const applied: number[] = [];
  const requestedCursors: number[] = [];
  const pending: Array<ReturnType<typeof deferred<AuthoringEventsResponse>>> = [];
  let state = 'running';
  const poller = new DebugEventPoller({
    fetchPage: (_sessionId, afterSequence) => {
      requestedCursors.push(afterSequence);
      const request = deferred<AuthoringEventsResponse>();
      pending.push(request);
      return request.promise;
    },
    applySnapshot: (snapshot) => { state = snapshot.debugState; },
    applyEvent: (item) => { applied.push(item.sequence); },
    onError: () => assert.fail('no error expected'),
    getDebugState: () => state,
    timer
  });

  poller.start('session-a');
  pending[0].resolve(page([event(2), event(1), event(2)], 2));
  await flush();
  assert.deepEqual(applied, [1, 2]);
  assert.equal(poller.lastSequence, 2);

  timer.fireNext();
  pending[1].resolve(page([event(2), event(3)], 1));
  await flush();
  assert.deepEqual(requestedCursors, [0, 2]);
  assert.deepEqual(applied, [1, 2, 3]);
  assert.equal(poller.lastSequence, 3, 'a stale server cursor must not move the client cursor backwards');
  poller.stop();
});

test('terminal debug states stop scheduling and a completion event is also treated as terminal', async () => {
  for (const finalState of ['completed', 'failed', 'aborted']) {
    const timer = new ManualTimer();
    let state = 'idle';
    const request = deferred<AuthoringEventsResponse>();
    const poller = new DebugEventPoller({
      fetchPage: () => request.promise,
      applySnapshot: (snapshot) => { state = snapshot.debugState; },
      applyEvent: () => { state = finalState; },
      onError: () => assert.fail('no error expected'),
      getDebugState: () => state,
      timer
    });
    poller.start(`session-${finalState}`);
    request.resolve(page([event(1, 'runCompleted')], 1));
    await flush();
    assert.equal(timer.size, 0, `${finalState} must not schedule another request`);
  }

  const timer = new ManualTimer();
  const request = deferred<AuthoringEventsResponse>();
  const poller = new DebugEventPoller({
    fetchPage: () => request.promise,
    applySnapshot: (snapshot) => { snapshot.debugState = 'completed'; },
    applyEvent: () => assert.fail('no events expected'),
    onError: () => assert.fail('no error expected'),
    getDebugState: () => 'completed',
    timer
  });
  poller.start('session-completed');
  request.resolve(page([], 0, 'running'));
  await flush();
  assert.equal(timer.size, 0);
});

test('a delayed response from a stopped generation is ignored after a new debug run starts', async () => {
  const timer = new ManualTimer();
  const applied: number[] = [];
  const pending = new Map<string, ReturnType<typeof deferred<AuthoringEventsResponse>>>();
  let state = 'idle';
  const poller = new DebugEventPoller({
    fetchPage: (sessionId) => {
      const request = deferred<AuthoringEventsResponse>();
      pending.set(sessionId, request);
      return request.promise;
    },
    applySnapshot: (snapshot) => { state = snapshot.debugState; },
    applyEvent: (item) => { applied.push(item.sequence); },
    onError: () => assert.fail('no error expected'),
    getDebugState: () => state,
    timer
  });

  poller.start('session-old');
  poller.stop();
  poller.start('session-new');
  pending.get('session-old')!.resolve({ ...page([event(99)], 99), sessionId: 'session-old' });
  await flush();
  assert.deepEqual(applied, []);
  assert.equal(state, 'idle');
  assert.equal(poller.lastSequence, 0);
  assert.equal(timer.size, 0);

  pending.get('session-new')!.resolve({ ...page([event(1)], 1), sessionId: 'session-new' });
  await flush();
  assert.deepEqual(applied, [1]);
  assert.equal(state, 'running');
  assert.equal(poller.lastSequence, 1);
  assert.equal(timer.size, 1);
  poller.stop();
});

test('only a failure from the active generation stops polling and is reported once', async () => {
  const timer = new ManualTimer();
  const errors: unknown[] = [];
  const pending = new Map<string, ReturnType<typeof deferred<AuthoringEventsResponse>>>();
  const poller = new DebugEventPoller({
    fetchPage: (sessionId) => {
      const request = deferred<AuthoringEventsResponse>();
      pending.set(sessionId, request);
      return request.promise;
    },
    applySnapshot: () => undefined,
    applyEvent: () => undefined,
    onError: (reason) => { errors.push(reason); },
    getDebugState: () => 'running',
    timer
  });

  poller.start('session-old');
  poller.stop();
  poller.start('session-current');
  const stale = new Error('old request was cancelled');
  pending.get('session-old')!.reject(stale);
  await flush();
  assert.deepEqual(errors, []);
  assert.equal(timer.size, 0);

  const current = new Error('current request failed');
  pending.get('session-current')!.reject(current);
  await flush();
  assert.deepEqual(errors, [current]);
  assert.equal(timer.size, 0);
});

test('every debug terminal label, including terminated returned by the runner, stops polling', async () => {
  assert.deepEqual([...DEBUG_TERMINAL_STATES].sort(), ['aborted', 'completed', 'failed', 'terminated']);
  for (const terminal of DEBUG_TERMINAL_STATES) {
    const timer = new ManualTimer();
    let current = 'running';
    let requests = 0;
    const poller = new DebugEventPoller({
      fetchPage: async () => {
        requests++;
        current = terminal;
        return { ...page([], 0, terminal), debugState: terminal };
      },
      applySnapshot: () => undefined,
      applyEvent: () => undefined,
      onError: () => undefined,
      getDebugState: () => current,
      timer
    });
    poller.start('session-terminal');
    await flush();
    assert.equal(timer.size, 0, `${terminal} must not schedule another request`);
    assert.equal(requests, 1);
    poller.stop();
  }
});
