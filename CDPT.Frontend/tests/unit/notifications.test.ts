import assert from 'node:assert/strict';
import test from 'node:test';
import {
  clearErrorNotifications,
  dismissNotification,
  notificationDurationMs,
  notify,
  useNotifications
} from '../../src/notifications.ts';

test('clearing authentication errors leaves unrelated notifications untouched', () => {
  const { notifications } = useNotifications();
  notify('info', 'keep info', 60_000);
  notify('warning', 'keep warning', 60_000);
  notify('error', 'old authentication error one', 60_000);
  notify('error', 'old authentication error two', 60_000);

  clearErrorNotifications();

  assert.deepEqual(notifications.value.map((item) => item.message), ['keep info', 'keep warning']);
  for (const item of [...notifications.value]) dismissNotification(item.id);
  assert.equal(notifications.value.length, 0);
});

test('information notifications use a configurable two-second default', () => {
  const { notifications } = useNotifications();
  notify('info', 'short information message');
  notify('warning', 'keep warning');
  try {
    assert.equal(notifications.value[0].timeoutMs, 2000);
    assert.equal(notifications.value[1].timeoutMs, 10000);
    assert.equal(notificationDurationMs('info', '2750'), 2750);
    assert.equal(notificationDurationMs('info', 'not-a-number'), 2000);
    assert.equal(notificationDurationMs('info', '0'), 2000);
    assert.equal(notificationDurationMs('warning', '2500'), 2500);
  } finally {
    for (const item of [...notifications.value]) dismissNotification(item.id);
  }
});
