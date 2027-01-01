import { test, expect, type Page, type WebSocketRoute } from '@playwright/test';

const planId = '11111111-1111-1111-1111-111111111111';
const profileId = '22222222-2222-2222-2222-222222222222';
const sessionId = '33333333-3333-3333-3333-333333333333';
const runId = '44444444-4444-4444-4444-444444444444';
const plans = [
  { planId, name: 'X21_RF_TEST', version: '1' },
  { planId: '55555555-5555-5555-5555-555555555555', name: 'X22_TEST', version: '2' }
];

async function mockBackend(page: Page) {
  let socket: WebSocketRoute | undefined;
  const control = {
    state: 2,
    results: [] as { key: string; value: string }[],
    onStart: undefined as (() => Promise<void> | void) | undefined,
    emit(eventType: string, payload: Record<string, unknown>, eventRunId = runId) {
      if (!socket) throw new Error('Realtime socket not connected.');
      socket.send(JSON.stringify({ type: 1, target: eventType, arguments: [{ eventType, sessionId, runId: eventRunId, timestamp: new Date().toISOString(), payload }] }) + '\u001e');
    }
  };
  await page.route('**/health', (route) => route.fulfill({ body: 'Healthy' }));
  await page.route('**/api/v1/**', async (route) => {
    const path = new URL(route.request().url()).pathname.replace(/^\/(execution-api|authoring-api)/, '');
    let body: unknown;
    if (path === '/api/v1/plans') body = plans;
    else if (path === `/api/v1/plans/${planId}`) body = { ...plans[0], sourceUri: 'C:/Plans/X21.TapPlan' };
    else if (path === '/api/v1/profiles') body = [{ profileId, name: 'DutRight', version: '1' }];
    else if (path === '/api/v1/sessions') body = { sessionId, state: 0, createdAt: new Date().toISOString() };
    else if (path.endsWith('/profile/select') || path.endsWith('/plan/select')) body = { sessionId, state: 1 };
    else if (path.endsWith('/runs')) {
      await control.onStart?.();
      body = { runId, state: 2, startedAt: new Date().toISOString() };
    }
    else if (path.endsWith('/abort')) {
      control.state = 7;
      body = { runId, sessionId, state: 7 };
    }
    else if (path.endsWith('/status')) body = { runId, sessionId, state: control.state, endedAt: control.state >= 5 ? new Date().toISOString() : null };
    else if (path.endsWith('/results')) body = { runId, results: control.results };
    else return route.fulfill({ status: 404 });
    await route.fulfill({ json: body });
  });
  await page.route('**/hubs/execution/negotiate?*', (route) => route.fulfill({ json: {
    negotiateVersion: 1,
    connectionId: 'test',
    connectionToken: 'test',
    availableTransports: [{ transport: 'WebSockets', transferFormats: ['Text', 'Binary'] }]
  } }));
  await page.routeWebSocket('**/hubs/execution?*', (route) => {
    socket = route;
    route.onMessage((message) => {
      if (String(message).includes('"protocol"')) route.send('{}\u001e');
    });
  });
  return control;
}

const backends = new WeakMap<Page, Awaited<ReturnType<typeof mockBackend>>>();

async function openStart(page: Page) {
  await page.getByRole('button', { name: 'Start Testing', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  return dialog;
}

async function choosePlan(page: Page) {
  const dialog = await openStart(page);
  await dialog.getByLabel('Serial Number (SN)').fill('SN123');
  await dialog.getByLabel('Product Code', { exact: true }).fill(' x21 ');
  await dialog.getByRole('button', { name: 'Fetch Available TapPlans' }).click();
  await dialog.getByRole('combobox', { name: 'TapPlan', exact: true }).press('ArrowDown');
  await page.getByRole('option', { name: 'X21_RF_TEST (1)' }).click();
  await expect(dialog.getByRole('button', { name: 'Run Selected TapPlan' })).toBeEnabled();
  return dialog;
}

test.beforeEach(async ({ page }) => {
  backends.set(page, await mockBackend(page));
  await page.goto('/');
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeVisible();
});

test('renders real Vuetify controls and requires identity before lookup', async ({ page }) => {
  expect(await page.locator('v-btn, v-dialog, v-card').count()).toBe(0);
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Production');
  await expect(page.locator('.status-line')).not.toContainText('Factory Mode');
  await expect(page.getByText('Common Development & Production Test Platformn', { exact: true })).toBeVisible();
  await expect(page.getByText('CDPT 1', { exact: true })).toHaveCount(0);
  await expect(page.getByTestId('elapsed-time')).toHaveText('Elapsed testing time: 0 s');
  await expect(page.getByTestId('test-case-count')).toHaveText('No run started.');
  await expect(page.getByText('No run started.', { exact: true })).toHaveCount(1);
  await expect(page.locator('.summary-panel')).toHaveCount(0);
  await expect(page.getByRole('progressbar', { name: 'Test-case progress' })).toBeVisible();
  await expect(page.getByRole('progressbar', { name: 'Test-case progress' })).toHaveAttribute('aria-valuetext', 'No run started.');
  await expect(page.getByRole('button', { name: 'Stop Testing', exact: true })).toBeDisabled();
  await expect(page.getByRole('combobox', { name: 'TapPlan', exact: true })).toHaveCount(0);
  const dialog = await openStart(page);
  await expect(dialog.getByRole('button', { name: 'Fetch Available TapPlans' })).toBeDisabled();
  await dialog.getByLabel('Serial Number (SN)').fill('SN123');
  await expect(dialog.getByRole('button', { name: 'Fetch Available TapPlans' })).toBeDisabled();
  await expect(dialog.getByRole('button', { name: 'Run Selected TapPlan' })).toBeDisabled();
});

test('filters fresh plans by product and invalidates selection on edits', async ({ page }) => {
  const dialog = await choosePlan(page);
  await dialog.getByRole('combobox', { name: 'TapPlan', exact: true }).press('ArrowDown');
  await expect(page.getByRole('option', { name: 'X21_RF_TEST (1)' })).toBeVisible();
  await expect(page.getByRole('option', { name: 'X22_TEST (2)' })).toHaveCount(0);
  await page.getByRole('option', { name: 'X21_RF_TEST (1)' }).click();
  await dialog.getByLabel('Product Code', { exact: true }).fill('X22');
  await expect(dialog.getByRole('combobox', { name: 'TapPlan', exact: true })).toHaveCount(0);
  await expect(dialog.getByRole('button', { name: 'Run Selected TapPlan' })).toBeDisabled();
  await dialog.getByRole('button', { name: 'Fetch Available TapPlans' }).click();
  await dialog.getByRole('combobox', { name: 'TapPlan', exact: true }).press('ArrowDown');
  await expect(page.getByRole('option', { name: 'X22_TEST (2)' })).toBeVisible();
});

test('shows an empty state without offering unrelated plans', async ({ page }) => {
  const dialog = await openStart(page);
  await dialog.getByLabel('Serial Number (SN)').fill('SN123');
  await dialog.getByLabel('Product Code', { exact: true }).fill('NO-MATCH');
  await dialog.getByRole('button', { name: 'Fetch Available TapPlans' }).click();
  await expect(dialog.getByText('No TapPlans match this product code.', { exact: false })).toBeVisible();
  await expect(dialog.getByRole('button', { name: 'Run Selected TapPlan' })).toBeDisabled();
});

test('keeps failed starts open with operator input intact', async ({ page }) => {
  await page.route(`**/api/v1/sessions/${sessionId}/runs`, (route) => route.fulfill({ status: 500, body: 'Runner unavailable' }));
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog.getByRole('alert').filter({ hasText: 'Runner unavailable' })).toBeVisible();
  await expect(dialog.getByLabel('Serial Number (SN)')).toHaveValue('SN123');
  await expect(dialog.getByRole('button', { name: 'Run Selected TapPlan' })).toBeEnabled();
});

test('starts selected plan and stops from page with settings locked during execution', async ({ page }) => {
  const dialog = await choosePlan(page);
  const selection = page.waitForRequest((request) => request.url().endsWith('/plan/select'));
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  expect((await selection).postDataJSON()).toEqual({ planId, sourceUri: 'C:/Plans/X21.TapPlan', version: '1' });
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Settings / Profile', exact: true })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Stop Testing', exact: true })).toBeEnabled();
  const abort = page.waitForRequest((request) => request.url().endsWith('/abort'));
  await page.getByRole('button', { name: 'Stop Testing', exact: true }).click();
  expect((await abort).method()).toBe('POST');
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeEnabled();
  await expect(page.getByRole('button', { name: 'Settings / Profile', exact: true })).toBeEnabled();
  await expect(page.getByTestId('final-verdict')).toHaveText('ABORT');
});

test('counts finished cases without counting measurements or replay and resets each run', async ({ page }) => {
  const control = backends.get(page)!;
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  control.emit('RunProgress', { completedSteps: 0, totalSteps: 4 });
  const finished = { stepId: 'case-1', stepName: 'Voltage', verdict: 'Pass' };
  control.emit('StepFinished', finished);
  control.emit('StepFinished', finished);
  control.emit('ResultPublished', { stepId: 'case-1', resultName: 'Measurement', value: 12, verdict: 'Pass' });
  control.results.push({ key: 'StepFinished', value: JSON.stringify(finished) });
  await expect(page.getByTestId('test-case-count')).toHaveText('1 / 4 test cases executed');
  await expect(page.getByRole('progressbar', { name: 'Test-case progress' })).toHaveAttribute('aria-valuenow', '25');
  await page.waitForResponse((response) => response.url().endsWith('/results'));
  await expect(page.getByTestId('test-case-count')).toHaveText('1 / 4 test cases executed');
  control.emit('RunProgress', { completedSteps: 2, totalSteps: 4 });
  control.emit('RunProgress', { completedSteps: 1, totalSteps: 4 });
  await expect(page.getByTestId('test-case-count')).toHaveText('2 / 4 test cases executed');
  await expect(page.getByRole('progressbar', { name: 'Test-case progress' })).toHaveAttribute('aria-valuenow', '50');
  await page.getByRole('button', { name: 'Stop Testing', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeEnabled();
  await expect(page.getByTestId('test-case-count')).toHaveText('2 / 4 test cases executed');
  control.state = 2;
  control.results = [];
  const nextDialog = await choosePlan(page);
  await nextDialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(nextDialog).toBeHidden();
  await expect(page.getByTestId('test-case-count')).toHaveText('0 test cases executed (total unknown)');
});

test('updates elapsed time during a pending status request and freezes on stop', async ({ page }) => {
  await page.clock.install();
  const control = backends.get(page)!;
  let release!: () => void;
  const gate = new Promise<void>((resolve) => { release = resolve; });
  await page.route('**/status', async (route) => {
    await gate;
    await route.fulfill({ json: { runId, sessionId, state: control.state } });
  });
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  await page.clock.fastForward(3000);
  await expect(page.getByTestId('elapsed-time')).not.toHaveText('Elapsed testing time: 0 s');
  control.emit('StepFinished', { stepName: 'Case without total', verdict: 'Pass' });
  await expect(page.getByTestId('test-case-count')).toHaveText('1 test cases executed (total unknown)');
  await page.getByRole('button', { name: 'Stop Testing', exact: true }).click();
  release();
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeEnabled();
  const stoppedTime = await page.getByTestId('elapsed-time').textContent();
  await page.clock.fastForward(5000);
  await expect(page.getByTestId('elapsed-time')).toHaveText(stoppedTime!);
});

test('settings and profile use a separate dialog', async ({ page }) => {
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByLabel('Execution API Base URL')).toBeVisible();
  await expect(dialog.getByRole('combobox', { name: 'Profile (editable only when idle)' })).toBeEnabled();
  await expect(dialog.getByLabel('Serial Number (SN)')).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Close', exact: true }).click();
  await expect(dialog).toBeHidden();
});

test('selects and persists testing mode without interrupting an active health check', async ({ page }) => {
  let release!: () => void;
  const gate = new Promise<void>((resolve) => { release = resolve; });
  await page.route('**/health', async (route) => { await gate; await route.fulfill({ body: 'Healthy' }); });
  await page.reload();
  await expect(page.getByText('Checking backend connection…', { exact: false })).toBeVisible();
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('combobox', { name: 'Testing Mode', exact: true }).press('ArrowDown');
  await expect(page.getByRole('option')).toHaveCount(2);
  await page.getByRole('option', { name: 'Engineering', exact: true }).click();
  await dialog.getByRole('button', { name: 'Close', exact: true }).click();
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Engineering');
  release();
  await expect(page.getByText('Backend connected.', { exact: false })).toBeVisible();
  await page.reload();
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Engineering');
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  await page.getByRole('dialog').getByRole('combobox', { name: 'Testing Mode', exact: true }).press('ArrowDown');
  await page.getByRole('option', { name: 'Production', exact: true }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Close', exact: true }).click();
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Production');
});

test('defaults legacy settings files to Production and rejects unsupported modes', async ({ page }) => {
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  const dialog = page.getByRole('dialog');
  const fileInput = dialog.locator('input[type=file]');
  const configuration = { executionApiBaseUrl: '/execution-api', authoringApiBaseUrl: '/authoring-api' };
  await fileInput.setInputFiles({ name: 'mode.json', mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify({ ...configuration, testingMode: 'Engineering' })) });
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Engineering');
  await fileInput.setInputFiles({ name: 'invalid-mode.json', mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify({ ...configuration, testingMode: 'Unsupported' })) });
  await expect(dialog.getByRole('alert').filter({ hasText: 'Testing mode must be Production or Engineering.' })).toBeVisible();
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Engineering');
  await fileInput.setInputFiles({ name: 'legacy.json', mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify(configuration)) });
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Production');
});

test('renders before health check finishes and reports offline status without an unhandled error', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  let release!: () => void;
  const gate = new Promise<void>((resolve) => { release = resolve; });
  await page.route('**/health', async (route) => { await gate; await route.abort('connectionrefused'); });
  let lookups = 0;
  page.on('request', (request) => { if (/\/api\/v1\/(plans|profiles)$/.test(request.url())) lookups++; });
  await page.reload();
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeEnabled();
  await expect(page.getByText('Checking backend connection…', { exact: false })).toBeVisible();
  expect(lookups).toBe(0);
  release();
  await expect(page.getByText('Backend unavailable.', { exact: false })).toBeVisible();
  expect(errors).toEqual([]);
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  await expect(page.getByRole('dialog').getByLabel('Execution API Base URL')).toBeEnabled();
});

test('imports and exports local configuration without exporting the token', async ({ page }) => {
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.locator('input[type=file]').setInputFiles({
    name: 'cdpt-settings.json', mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify({ executionApiBaseUrl: 'http://localhost:5275', authoringApiBaseUrl: 'http://localhost:5120', testingMode: 'Engineering' }))
  });
  await expect(dialog.getByLabel('Execution API Base URL')).toHaveValue('http://localhost:5275');
  await dialog.getByLabel('JWT Access Token').fill('secret-token');
  const downloadEvent = page.waitForEvent('download');
  await dialog.getByRole('button', { name: 'Save Settings File' }).click();
  const download = await downloadEvent;
  expect(download.suggestedFilename()).toBe('cdpt-settings.json');
  const stream = await download.createReadStream();
  const chunks: Buffer[] = [];
  for await (const chunk of stream!) chunks.push(Buffer.from(chunk));
  const exported = JSON.parse(Buffer.concat(chunks).toString());
  expect(exported.executionApiBaseUrl).toBe('http://localhost:5275');
  expect(exported.testingMode).toBe('Engineering');
  expect(exported.accessToken).toBeUndefined();
  await page.reload();
  await expect(page.locator('.status-line')).toContainText('Testing Mode: Engineering');
  await page.getByRole('button', { name: 'Settings / Profile', exact: true }).click();
  await expect(page.getByRole('dialog').getByLabel('Execution API Base URL')).toHaveValue('http://localhost:5275');
});

test('fetches profiles with plans and uses the selected profile on confirmation', async ({ page }) => {
  const secondProfileId = '66666666-6666-6666-6666-666666666666';
  await page.route('**/api/v1/profiles', (route) => route.fulfill({ json: [
    { profileId, name: 'DutRight', version: '1' }, { profileId: secondProfileId, name: 'DutLeft', version: '1' }
  ] }));
  const dialog = await choosePlan(page);
  await dialog.getByRole('combobox', { name: 'Profile', exact: true }).press('ArrowDown');
  await page.getByRole('option', { name: 'DutLeft', exact: true }).click();
  const selection = page.waitForRequest((request) => request.url().endsWith('/profile/select'));
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  expect((await selection).postDataJSON()).toEqual({ profileId: secondProfileId });
});

test('renders live step colors, ignores foreign runs, and deduplicates replayed results', async ({ page }) => {
  const control = backends.get(page)!;
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  control.emit('StepFinished', { step: 'Foreign', verdict: 'Fail' }, 'other-run');
  for (const verdict of ['Pass', 'Fail', 'Abort', 'NotSet']) {
    const payload = { step: `Step-${verdict}`, verdict, result: '1', timestamp: '2026-01-01T10:00:00Z' };
    control.emit('StepFinished', payload);
    control.results.push({ key: 'StepFinished', value: JSON.stringify(payload) });
    await expect(page.locator(`tr.${verdict.toLowerCase()}-row`)).toContainText(`Step-${verdict}`);
  }
  const polled = page.waitForResponse((response) => response.url().endsWith('/results'));
  await polled;
  await expect(page.locator('tbody tr')).toHaveCount(4);
  await expect(page.getByText('Foreign', { exact: true })).toHaveCount(0);
  control.state = 5;
  control.emit('RunCompleted', { state: 5 });
  await expect(page.getByTestId('final-verdict')).toHaveText('FAIL');
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeEnabled();
});

test('recovers step results and numeric completion by polling without a hub', async ({ page }) => {
  await page.route('**/hubs/execution/negotiate?*', (route) => route.fulfill({ status: 503 }));
  const control = backends.get(page)!;
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  control.results.push({ key: 'StepFinished', value: JSON.stringify({ StepName: 'Recovered', Verdict: 'Pass', DurationMs: 42 }) });
  await expect(page.locator('tr.pass-row')).toContainText('Recovered');
  control.state = 5;
  await expect(page.getByTestId('final-verdict')).toHaveText('PASS');
  await expect(page.getByRole('button', { name: 'Stop Testing', exact: true })).toBeDisabled();
});

test('retains step and completion events arriving before the start response', async ({ page }) => {
  const control = backends.get(page)!;
  control.onStart = async () => {
    control.emit('StepFinished', { step: 'Early step', verdict: 'Pass' });
    control.emit('RunCompleted', { state: 5, verdict: 'Pass' });
    control.state = 5;
    await new Promise((resolve) => setTimeout(resolve, 150));
  };
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.locator('tr.pass-row')).toContainText('Early step');
  await expect(page.getByTestId('final-verdict')).toHaveText('PASS');
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeEnabled();
});

test('keeps Stop available after abort failure and displays backend exceptions', async ({ page }) => {
  const control = backends.get(page)!;
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  await page.route('**/abort', (route) => route.fulfill({ status: 500, body: 'Abort rejected' }));
  await page.getByRole('button', { name: 'Stop Testing', exact: true }).click();
  await expect(page.getByText('Abort rejected', { exact: false })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Stop Testing', exact: true })).toBeEnabled();
  control.emit('ErrorRaised', { message: 'Instrument disconnected' });
  control.state = 6;
  control.emit('RunCompleted', { state: 6 });
  await expect(page.getByText('Instrument disconnected', { exact: true })).toBeVisible();
  await expect(page.getByTestId('final-verdict')).toHaveText('FAIL');
});

test('does not declare a run stopped while abort is still pending', async ({ page }) => {
  const control = backends.get(page)!;
  const dialog = await choosePlan(page);
  await dialog.getByRole('button', { name: 'Run Selected TapPlan' }).click();
  await expect(dialog).toBeHidden();
  await page.route('**/abort', (route) => {
    control.state = 4;
    return route.fulfill({ json: { runId, sessionId, state: 4 } });
  });
  await page.getByRole('button', { name: 'Stop Testing', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Start Testing', exact: true })).toBeDisabled();
  await expect(page.getByTestId('final-verdict')).toHaveText('Running');
  control.state = 7;
  await expect(page.getByTestId('final-verdict')).toHaveText('ABORT');
});
