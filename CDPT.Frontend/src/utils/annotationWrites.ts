export interface AnnotationWriteTicket {
  key: string;
  stepId: string;
  sequence: number;
}

interface AnnotationWriteEntry {
  latest: number;
  pending: number;
  error: string;
}

/**
 * Tracks annotation writes by step and field. A response can only change the state of the
 * latest ticket for its own field; it can never clear another field's error or overwrite
 * the result of a newer write to the same field.
 */
export class AnnotationWriteTracker {
  private readonly entries = new Map<string, AnnotationWriteEntry>();
  private nextSequence = 0;

  static key(stepId: string, path: string): string {
    return `${stepId}\u0000${path}`;
  }

  begin(stepId: string, path: string): AnnotationWriteTicket {
    const key = AnnotationWriteTracker.key(stepId, path);
    const sequence = ++this.nextSequence;
    const entry = this.entries.get(key) ?? { latest: 0, pending: 0, error: '' };
    entry.latest = sequence;
    entry.pending += 1;
    this.entries.set(key, entry);
    return { key, stepId, sequence };
  }

  succeed(ticket: AnnotationWriteTicket): boolean {
    return this.settle(ticket, '');
  }

  fail(ticket: AnnotationWriteTicket, message: string): boolean {
    return this.settle(ticket, message || 'Annotation write failed.');
  }

  errorFor(stepId: string, path: string): string {
    return this.entries.get(AnnotationWriteTracker.key(stepId, path))?.error ?? '';
  }

  pendingFor(stepId: string, path: string): boolean {
    return (this.entries.get(AnnotationWriteTracker.key(stepId, path))?.pending ?? 0) > 0;
  }

  statesFor(stepId: string): Record<string, { error: string; pending: boolean }> {
    const prefix = `${stepId}\u0000`;
    const states: Record<string, { error: string; pending: boolean }> = {};
    for (const [key, entry] of this.entries) {
      if (!key.startsWith(prefix)) continue;
      states[key.slice(prefix.length)] = { error: entry.error, pending: entry.pending > 0 };
    }
    return states;
  }

  pendingCount(stepId?: string): number {
    let count = 0;
    const prefix = stepId === undefined ? '' : `${stepId}\u0000`;
    for (const [key, entry] of this.entries)
      if (key.startsWith(prefix)) count += entry.pending;
    return count;
  }

  hasErrors(stepId: string): boolean {
    const prefix = `${stepId}\u0000`;
    return [...this.entries.entries()].some(([key, entry]) => key.startsWith(prefix) && entry.error !== '');
  }

  forgetSteps(validStepIds: ReadonlySet<string>): void {
    for (const key of this.entries.keys()) {
      if (!validStepIds.has(key.slice(0, key.indexOf('\u0000')))) this.entries.delete(key);
    }
  }

  private settle(ticket: AnnotationWriteTicket, error: string): boolean {
    const entry = this.entries.get(ticket.key);
    if (!entry) return false;
    entry.pending = Math.max(0, entry.pending - 1);
    if (entry.latest !== ticket.sequence) {
      if (entry.pending === 0 && !entry.error) this.entries.delete(ticket.key);
      return false;
    }
    entry.error = error;
    if (entry.pending === 0 && !entry.error) this.entries.delete(ticket.key);
    return true;
  }
}

/** Runs asynchronous annotation writes one at a time, in submission order. */
export class SerialTaskQueue {
  private tail: Promise<void> = Promise.resolve();

  enqueue<T>(task: () => Promise<T>): Promise<T> {
    const run = this.tail.then(task, task);
    this.tail = run.then(() => undefined, () => undefined);
    return run;
  }
}
