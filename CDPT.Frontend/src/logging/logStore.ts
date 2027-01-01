/**
 * Browser-side local log store.
 *
 * Logs are split into two logical folders, represented by two IndexedDB databases:
 *   cdpt-logs-execution-v1
 *   cdpt-logs-development-v1
 *
 * Each database contains the operation/api/exception/debug streams. A stream is rotated into
 * 2 MB segments and only the latest 10 segments are kept. Writes are queued and batched so UI
 * code never blocks on storage.
 */
export type LogCategory = 'execution' | 'development';
export type LogStream = 'operation' | 'api' | 'exception' | 'debug';

interface LogSegment {
  id: string;
  stream: LogStream;
  sequence: number;
  createdAt: number;
  bytes: number;
  lines: string[];
}

const DB_PREFIX = 'cdpt-logs';
const STORE_NAME = 'segments';
const MAX_BYTES = 2 * 1024 * 1024;
const MAX_SEGMENTS = 10;
const queue = new Map<string, string[]>();
const flushing = new Set<string>();
const databasePromises = new Map<LogCategory, Promise<IDBDatabase | null>>();

function streamKey(category: LogCategory, stream: LogStream): string {
  return `${category}/${stream}`;
}

function databaseName(category: LogCategory): string {
  return `${DB_PREFIX}-${category}-v1`;
}

function openDatabase(category: LogCategory): Promise<IDBDatabase | null> {
  const existing = databasePromises.get(category);
  if (existing) return existing;
  const promise = new Promise<IDBDatabase | null>((resolve) => {
    if (typeof indexedDB === 'undefined') {
      resolve(null);
      return;
    }
    const request = indexedDB.open(databaseName(category), 1);
    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(STORE_NAME)) {
        const store = db.createObjectStore(STORE_NAME, { keyPath: 'id' });
        store.createIndex('stream', 'stream', { unique: false });
      }
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => resolve(null);
    request.onblocked = () => resolve(null);
  });
  databasePromises.set(category, promise);
  return promise;
}

function byteLength(value: string): number {
  return new TextEncoder().encode(value).length;
}

function enqueue(category: LogCategory, stream: LogStream, line: string) {
  const key = streamKey(category, stream);
  const lines = queue.get(key) ?? [];
  lines.push(line);
  queue.set(key, lines);
  if (flushing.has(key)) return;
  flushing.add(key);
  setTimeout(() => void flush(category, stream), 25);
}

async function flush(category: LogCategory, stream: LogStream) {
  const key = streamKey(category, stream);
  const db = await openDatabase(category);
  const pending = queue.get(key) ?? [];
  queue.set(key, []);
  if (!db || pending.length === 0) {
    flushing.delete(key);
    return;
  }

  try {
    const segments = await readSegments(db, stream);
    let current = segments.sort((a, b) => a.sequence - b.sequence).at(-1);
    if (!current) {
      current = createSegment(category, stream);
    }

    for (const line of pending) {
      const lineBytes = byteLength(line) + 1;
      if (current.bytes > 0 && current.bytes + lineBytes > MAX_BYTES) {
        current = createSegment(category, stream);
      }
      current.lines.push(line);
      current.bytes += lineBytes;
    }

    await writeSegment(db, current);
    await pruneSegments(db, stream);
  } catch {
    // Logging must never break the application. The queue is best effort if storage is unavailable.
  } finally {
    flushing.delete(key);
    if ((queue.get(key)?.length ?? 0) > 0) {
      flushing.add(key);
      setTimeout(() => void flush(category, stream), 25);
    }
  }
}

function createSegment(category: LogCategory, stream: LogStream): LogSegment {
  return {
    id: `${category}-${stream}-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
    stream,
    sequence: Date.now(),
    createdAt: Date.now(),
    bytes: 0,
    lines: []
  };
}

function readSegments(db: IDBDatabase, stream: LogStream): Promise<LogSegment[]> {
  return new Promise((resolve) => {
    const transaction = db.transaction(STORE_NAME, 'readonly');
    const index = transaction.objectStore(STORE_NAME).index('stream');
    const request = index.getAll(stream);
    request.onsuccess = () => resolve((request.result as LogSegment[]) ?? []);
    request.onerror = () => resolve([]);
  });
}

function writeSegment(db: IDBDatabase, segment: LogSegment): Promise<void> {
  return new Promise((resolve) => {
    const transaction = db.transaction(STORE_NAME, 'readwrite');
    transaction.objectStore(STORE_NAME).put(segment);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => resolve();
  });
}

async function pruneSegments(db: IDBDatabase, stream: LogStream) {
  const segments = (await readSegments(db, stream)).sort((a, b) => b.sequence - a.sequence);
  for (const stale of segments.slice(MAX_SEGMENTS)) {
    await new Promise<void>((resolve) => {
      const transaction = db.transaction(STORE_NAME, 'readwrite');
      transaction.objectStore(STORE_NAME).delete(stale.id);
      transaction.oncomplete = () => resolve();
      transaction.onerror = () => resolve();
    });
  }
}

export function appendLogLine(category: LogCategory, stream: LogStream, line: string) {
  enqueue(category, stream, line);
}

export async function readLogSegments(category: LogCategory, stream: LogStream): Promise<LogSegment[]> {
  const db = await openDatabase(category);
  return db ? readSegments(db, stream) : [];
}

export async function clearLogs(category?: LogCategory, stream?: LogStream): Promise<void> {
  const categories: LogCategory[] = category ? [category] : ['execution', 'development'];
  for (const target of categories) {
    const db = await openDatabase(target);
    if (!db) continue;
    await new Promise<void>((resolve) => {
      const transaction = db.transaction(STORE_NAME, 'readwrite');
      const store = transaction.objectStore(STORE_NAME);
      if (stream) {
        const request = store.index('stream').openKeyCursor(IDBKeyRange.only(stream));
        request.onsuccess = () => {
          const cursor = request.result;
          if (cursor) {
            store.delete(cursor.primaryKey);
            cursor.continue();
          }
        };
      } else {
        store.clear();
      }
      transaction.oncomplete = () => resolve();
      transaction.onerror = () => resolve();
    });
  }
}
