import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ExecutionApiError,
  isRemoteAuthenticationFailure,
  isRemoteAuthorizationFailure,
  isUnrecoverableExecutionSession,
  isTransientExecutionError
} from '../../src/services/executionErrors.ts';

test('classifies unconfirmed transport and server failures as retryable', () => {
  for (const status of [null, 408, 429, 500, 502, 503, 504]) {
    const error = new ExecutionApiError('unconfirmed', status);
    assert.equal(error.transient, true, `status ${status}`);
    assert.equal(isTransientExecutionError(error), true, `status ${status}`);
  }
});

test('keeps authoritative request rejections final', () => {
  for (const status of [400, 401, 403, 404, 409, 422]) {
    const error = new ExecutionApiError('rejected', status, 'request_rejected');
    assert.equal(error.transient, false, `status ${status}`);
    assert.equal(isTransientExecutionError(error), false, `status ${status}`);
  }
});

test('preserves the existing message and treats unknown failures as unconfirmed', () => {
  const apiError = new ExecutionApiError('503 Service Unavailable', 503, 'unavailable');
  assert.equal(apiError.name, 'ExecutionApiError');
  assert.equal(apiError.message, '503 Service Unavailable');
  assert.equal(apiError.code, 'unavailable');
  assert.equal(isTransientExecutionError(new Error('unexpected client failure')), true);
  assert.equal(isTransientExecutionError('not an Error instance'), true);
});

test('only remote authentication mode treats a 401 as a login transition', () => {
  const revoked = new ExecutionApiError('401 Unauthorized: expired', 401);
  assert.equal(isRemoteAuthenticationFailure(revoked, 'RemoteAuthenticated'), true);
  assert.equal(isRemoteAuthenticationFailure(revoked, 'LocalTrusted'), false);
  assert.equal(isRemoteAuthenticationFailure(revoked, 'unknown'), false);
  assert.equal(isRemoteAuthenticationFailure(new ExecutionApiError('403 Forbidden', 403), 'RemoteAuthenticated'), false);
  assert.equal(isRemoteAuthenticationFailure(new ExecutionApiError('503 Unavailable', 503), 'RemoteAuthenticated'), false);
  assert.equal(isRemoteAuthenticationFailure(new Error('401 Unauthorized'), 'RemoteAuthenticated'), false);
});

test('discards a saved session when it is missing or owned by another remote identity', () => {
  for (const accessMode of ['RemoteAuthenticated', 'LocalTrusted']) {
    assert.equal(isUnrecoverableExecutionSession(new ExecutionApiError('404 Not Found', 404), accessMode), true);
  }
  assert.equal(isUnrecoverableExecutionSession(new ExecutionApiError('403 Forbidden', 403), 'RemoteAuthenticated'), true);
  assert.equal(isUnrecoverableExecutionSession(new ExecutionApiError('403 Forbidden', 403), 'LocalTrusted'), false);
  for (const status of [401, 409, 500]) {
    assert.equal(isUnrecoverableExecutionSession(new ExecutionApiError('other', status), 'RemoteAuthenticated'), false);
  }
  assert.equal(isUnrecoverableExecutionSession(new Error('404'), 'RemoteAuthenticated'), false);
});

test('only a remote 403 is an authorization failure during bootstrap', () => {
  const forbidden = new ExecutionApiError('403 Forbidden', 403);
  assert.equal(isRemoteAuthorizationFailure(forbidden, 'RemoteAuthenticated'), true);
  assert.equal(isRemoteAuthorizationFailure(forbidden, 'LocalTrusted'), false);
  assert.equal(isRemoteAuthorizationFailure(new ExecutionApiError('401 Unauthorized', 401), 'RemoteAuthenticated'), false);
  assert.equal(isRemoteAuthorizationFailure(new ExecutionApiError('404 Not Found', 404), 'RemoteAuthenticated'), false);
  assert.equal(isRemoteAuthorizationFailure(new Error('403 Forbidden'), 'RemoteAuthenticated'), false);
});
