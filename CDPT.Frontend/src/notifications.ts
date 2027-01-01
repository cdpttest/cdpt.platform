import { computed, ref } from 'vue';

export type NotificationKind = 'info' | 'warning' | 'error';

export interface AppNotification {
  id: number;
  kind: NotificationKind;
  message: string;
  timeoutMs: number;
}

const notifications = ref<AppNotification[]>([]);
const timers = new Map<number, ReturnType<typeof setTimeout>>();
let nextId = 1;

export const DEFAULT_NOTIFICATION_DURATION_MS: Readonly<Record<NotificationKind, number>> = {
  info: 2000,
  warning: 10000,
  error: 10000
};

export function notificationDurationMs(kind: NotificationKind, configured?: unknown) {
  const fallback = DEFAULT_NOTIFICATION_DURATION_MS[kind];
  if (configured === undefined || configured === null || configured === '') return fallback;
  const value = Number(configured);
  return Number.isFinite(value) && value > 0 ? value : fallback;
}

function durationFor(kind: NotificationKind) {
  return notificationDurationMs(kind, {
    info: import.meta.env?.VITE_NOTIFICATION_INFO_DURATION_MS,
    warning: import.meta.env?.VITE_NOTIFICATION_WARNING_DURATION_MS,
    error: import.meta.env?.VITE_NOTIFICATION_ERROR_DURATION_MS
  }[kind]);
}

export function notify(kind: NotificationKind, message: string, timeoutMs = durationFor(kind)) {
  if (!message.trim()) return;
  const item: AppNotification = { id: nextId++, kind, message, timeoutMs };
  notifications.value = [...notifications.value, item];
  const timer = setTimeout(() => dismissNotification(item.id), timeoutMs);
  timers.set(item.id, timer);
}

export function dismissNotification(id: number) {
  const timer = timers.get(id);
  if (timer) clearTimeout(timer);
  timers.delete(id);
  notifications.value = notifications.value.filter((item) => item.id !== id);
}

/** Authentication transitions must not leave an old error toast over the login page. */
export function clearErrorNotifications() {
  for (const item of notifications.value.filter((item) => item.kind === 'error')) {
    dismissNotification(item.id);
  }
}

export function useNotifications() {
  return {
    notifications,
    dismissNotification,
    count: computed(() => notifications.value.length)
  };
}
