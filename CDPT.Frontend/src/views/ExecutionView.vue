<template>
  <v-container fluid class="execution-root pa-2">
    <PageHeader
      :state="executionStore.stateLabel"
      :backend="executionStore.connectionState"
      :show-logout="canLogout"
      settings-source="execution"
      :settings-disabled="requiresExecutionLogin || executionStore.locked"
      @logout="onLogoutExecution"
    />

    <v-card
      v-if="requiresExecutionLogin"
      class="execution-login-card mx-auto my-8 pa-2"
      max-width="460"
      elevation="4"
      data-testid="execution-login"
    >
      <v-card-title>{{ t('execution.access.loginTitle') }}</v-card-title>
      <v-card-text>
        <v-alert
          v-if="executionStore.accessMode === 'unknown' && executionStore.backendConnection === 'disconnected'"
          type="error"
          variant="tonal"
          density="compact"
          class="mb-4"
          data-testid="execution-access-error"
        >
          {{ executionStore.connectionError || t('execution.backend.disconnected') }}
          <template #append>
            <v-btn size="small" variant="tonal" data-testid="execution-access-retry" @click="retryExecutionConnection">
              {{ t('execution.backend.retry') }}
            </v-btn>
          </template>
        </v-alert>
        <v-alert
          v-else-if="executionStore.accessMode === 'unknown'"
          type="info"
          variant="tonal"
          density="compact"
          class="mb-4"
        >{{ t('execution.access.checking') }}</v-alert>
        <template v-else>
          <p class="text-body-2 mb-4">{{ t('execution.access.loginHint') }}</p>
          <v-alert
            v-if="executionStore.authError"
            type="error"
            variant="tonal"
            density="compact"
            class="mb-3"
            data-testid="execution-login-error"
          >{{ executionStore.authError }}</v-alert>
          <v-form @submit.prevent="submitExecutionLogin">
            <v-text-field
              v-model="executionStore.authUsername"
              :label="t('execution.access.username')"
              autocomplete="username"
              variant="outlined"
              density="comfortable"
              data-testid="execution-username"
            />
            <v-text-field
              v-model="executionStore.authPassword"
              :label="t('execution.access.password')"
              type="password"
              autocomplete="current-password"
              variant="outlined"
              density="comfortable"
              data-testid="execution-password"
            />
            <v-btn
              type="submit"
              color="primary"
              block
              size="large"
              :loading="executionStore.authBusy"
              :disabled="executionStore.authBusy || !executionStore.authUsername.trim() || !executionStore.authPassword"
              data-testid="execution-login-submit"
            >{{ t('execution.access.login') }}</v-btn>
          </v-form>
        </template>
      </v-card-text>
    </v-card>

    <template v-else>
    <v-alert
      v-if="executionStore.backendConnection !== 'connected'"
      :type="executionStore.backendConnection === 'disconnected' ? 'error' : 'info'"
      variant="tonal"
      class="mb-2 connection-alert"
      role="status"
      data-testid="connection-alert"
    >
      <span v-if="executionStore.backendConnection === 'checking'">
        {{ t('execution.backend.checking') }} ({{ executionStore.connectionAttempts }} / 3)
      </span>
      <span v-else-if="executionStore.backendConnection === 'disconnected'">
        {{ executionStore.connectionError || t('execution.backend.disconnected') }}
      </span>
      <span v-else>{{ t('execution.backend.unchecked') }}</span>
    </v-alert>

    <v-card class="operator-panel mb-2" rounded="0">
      <v-card-text class="d-flex flex-wrap align-center ga-3">
        <div class="execution-progress">
          <div class="elapsed-time" data-testid="elapsed-time">
            {{ t('execution.elapsedTime') }}: <strong>{{ elapsedText }}</strong>
          </div>
          <div class="case-progress">
            <div class="progress-status mb-1" role="status" aria-live="polite" data-testid="progress-status">
              <template v-if="executionStore.startupStatus === 'loading'">
                <v-progress-circular
                  indeterminate
                  size="14"
                  width="2"
                  color="primary"
                  class="flex-shrink-0"
                  aria-hidden="true"
                />
                <span class="startup-status-text" data-testid="startup-status">loading</span>
              </template>
              <template v-else-if="executionStore.startupStatus === 'error'">
                <v-icon icon="mdi-alert-circle" color="error" size="18" class="flex-shrink-0" aria-hidden="true" />
                <span class="startup-status-text startup-status-error" data-testid="startup-status">error</span>
                <span
                  v-if="executionStore.startupError"
                  class="startup-error-detail text-truncate"
                  :title="executionStore.startupError"
                  data-testid="startup-error-message"
                >{{ executionStore.startupError }}</span>
                <v-btn
                  v-if="executionStore.pendingStart"
                  size="x-small"
                  variant="text"
                  color="error"
                  class="startup-retry-btn flex-shrink-0"
                  :loading="executionStore.busy"
                  :disabled="executionStore.busy || executionStore.backendConnection !== 'connected'"
                  data-testid="retry-start"
                  @click="retryPendingStart"
                >{{ t('execution.retryStart') }}</v-btn>
              </template>
              <span v-else data-testid="test-case-count">{{ testProgressText }}</span>
            </div>
            <v-progress-linear
              :model-value="executionStore.testProgressPercent"
              :indeterminate="executionStore.startupStatus === 'loading' || (executionStore.running && executionStore.totalTestCases === null)"
              :aria-label="t('execution.testProgress')"
              :color="executionStore.startupStatus === 'error' ? 'error' : 'primary'"
              height="12"
              rounded
              data-testid="test-progress"
            />
          </div>
        </div>
        <v-spacer />
        <v-btn
          color="primary"
          variant="flat"
          class="op-btn"
          prepend-icon="mdi-play"
          :disabled="executionStore.locked || executionStore.backendConnection !== 'connected'"
          data-testid="start-test"
          @click="showStartDialog = true"
        >
          {{ t('execution.startNewTest') }}
        </v-btn>
        <v-btn
          color="error"
          variant="flat"
          class="op-btn"
          prepend-icon="mdi-stop"
          :loading="executionStore.busy && executionStore.running"
          :disabled="!executionStore.running || executionStore.busy"
          data-testid="stop-test"
          @click="onStopRun"
        >
          {{ t('execution.abortActivePlan') }}
        </v-btn>
      </v-card-text>
    </v-card>

    <v-card v-if="executionStore.summary" class="summary-panel mb-2" rounded="0">
      <v-card-text class="summary-grid">
        <div>
          <div class="summary-label">{{ t('execution.serialNumber') }}</div>
          <div class="summary-value-lg">{{ executionStore.summary.serialNumber || '-' }}</div>
        </div>
        <div>
          <div class="summary-label">{{ t('execution.productCode') }}</div>
          <div class="summary-value-lg">{{ executionStore.summary.productCode || '-' }}</div>
        </div>
        <div>
          <div class="summary-label">{{ t('execution.profile') }}</div>
          <div class="summary-value">{{ executionStore.summary.profile || '-' }}</div>
        </div>
        <div>
          <div class="summary-label">{{ t('execution.start') }}</div>
          <div class="summary-value">{{ executionStore.summary.startTime }}</div>
        </div>
        <div>
          <div class="summary-label">{{ t('execution.stop') }}</div>
          <div class="summary-value">{{ executionStore.summary.stopTime }}</div>
        </div>
        <div>
          <div class="summary-label">{{ t('execution.duration') }}</div>
          <div class="summary-value">{{ executionStore.summary.duration }}</div>
        </div>
        <div class="verdict-cell">
          <div class="summary-label">{{ t('execution.status') }}</div>
          <div
            class="final-verdict"
            :class="summaryStatus.className"
            role="status"
            aria-live="polite"
            data-testid="final-verdict"
          >
            {{ summaryStatus.text }}
          </div>
        </div>
      </v-card-text>
    </v-card>

    <div class="workspace">
      <v-card class="merged-panel" rounded="0">
        <v-card-title class="panel-title d-flex justify-space-between align-center">
          <span>
            {{ t('execution.testPlan') }}: {{ executionStore.summary?.tapPlanName || '-' }}
            | {{ t('execution.testItems') }}: {{ executionStore.testItems.length }}
            | {{ t('execution.measurements') }}: {{ executionStore.stepResults.length }}
          </span>
          <div class="d-flex align-center ga-2">
            <v-switch v-model="autoscroll" inset :label="t('execution.autoscroll')" hide-details density="compact" />
            <v-chip
              size="small"
              variant="tonal"
              :color="executionStore.startupStatus === 'error' ? 'error' : (executionStore.startupStatus === 'loading' || executionStore.running ? 'primary' : 'default')"
              data-testid="run-state"
            >
              {{ executionStore.stateLabel }}
            </v-chip>
          </div>
        </v-card-title>
        <div class="items-table-wrap">
          <v-table ref="resultTable" density="compact" fixed-header class="result-table merged-table">
            <thead>
              <tr>
                <th class="index-col">#</th>
                <th class="step-col">{{ t('execution.step') }}</th>
                <th
                  v-for="column in mainColumns"
                  :key="column.key"
                  :class="{ 'numeric-col': columnTextAlign(column) === 'right' }"
                  :data-column-key="column.key"
                >{{ column.title }}</th>
                <th>{{ t('execution.duration') }}</th>
                <th>{{ t('execution.timestamp') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in testRows" :key="row.key" :class="rowClass(row)" :data-depth="row.depth" :data-row-key="row.key" :data-testid="row.isFirst ? 'test-item-row' : 'result-row'">
                <td class="step-index">{{ row.index ?? '' }}</td>
                <td class="step-name" :class="{ 'parent-step': !row.isLeaf }" :style="{ paddingLeft: `${12 + row.depth * 18}px` }">
                  <template v-if="row.isFirst">
                    {{ row.stepName }}
                    <v-progress-circular
                      v-if="row.status === 'Running'"
                      indeterminate
                      size="14"
                      width="2"
                      color="primary"
                      class="step-spinner"
                      data-testid="step-spinner"
                    />
                  </template>
                </td>
                <td
                  v-for="column in mainColumns"
                  :key="column.key"
                  :class="{
                    'numeric-cell': columnTextAlign(column) === 'right',
                    'result-value': column.key === 'value' || column.role === 'Value'
                  }"
                  :data-column-key="column.key"
                >
                  <template v-if="isVerdictColumn(column)">
                    <v-chip
                      v-if="mainCellVerdict(row, column) !== 'NotSet'"
                      size="x-small"
                      :color="statusColor(mainCellVerdict(row, column))"
                      variant="flat"
                    >
                      {{ verdictText(mainCellVerdict(row, column)) }}
                    </v-chip>
                  </template>
                  <template v-else>{{ mainCellText(row, column) }}</template>
                </td>
                <td>{{ row.duration }}</td>
                <td>{{ row.timestamp }}</td>
              </tr>
              <tr v-if="executionStore.testItems.length === 0">
                <td :colspan="mainColumns.length + 4" class="empty-row">{{ t('execution.noTestItems') }}</td>
              </tr>
            </tbody>
          </v-table>

          <div v-if="showWatermark" class="watermark" :class="watermarkClass" data-testid="watermark">
            {{ watermarkText }}
          </div>
        </div>
        <div
          v-if="extraResultTables.length > 0"
          class="extra-result-tables pa-2"
          data-testid="extra-result-tables"
        >
          <v-expansion-panels multiple variant="accordion" density="compact">
            <v-expansion-panel
              v-for="table in extraResultTables"
              :key="table.resultId"
              :value="table.resultId"
              data-testid="result-table-panel"
            >
              <v-expansion-panel-title>
                <span class="extra-table-title">{{ table.tableName || table.stepName || table.resultId }}</span>
                <span class="extra-table-meta">{{ table.stepName }} · {{ table.display.renderer }} · {{ table.display.rows.length }}</span>
              </v-expansion-panel-title>
              <v-expansion-panel-text>
                <ResultTableView :columns="table.display.columns" :rows="table.display.rows" />
              </v-expansion-panel-text>
            </v-expansion-panel>
          </v-expansion-panels>
        </div>
      </v-card>
    </div>

    <div
      v-if="settingsStore.settings.showLogs && logsExpanded"
      class="execution-splitter"
      title="Drag to resize results and log"
      @pointerdown="startLogResize"
    />
    <v-card
      v-if="settingsStore.settings.showLogs"
      class="log-panel"
      rounded="0"
      :style="{ height: logsExpanded ? `${executionLogHeight}px` : 'auto' }"
    >
      <div class="log-togglebar">
        <v-btn
          size="small"
          variant="text"
          class="log-toggle-btn"
          data-testid="log-toggle"
          :aria-expanded="logsExpanded"
          @click="logsExpanded = !logsExpanded"
        >
          <v-icon start class="log-toggle-icon">{{ logsExpanded ? 'mdi-chevron-right' : 'mdi-chevron-left' }}</v-icon>
          {{ logsExpanded ? t('execution.collapseLog') : t('execution.expandLog') }}
        </v-btn>
        <span class="log-title">{{ t('execution.logs') }} ({{ executionStore.filteredLogs.length }})</span>
        <v-spacer />
        <span class="text-caption log-level-label">{{ t('execution.logLevel') }}: {{ settingsStore.settings.logLevel }}</span>
      </div>
      <div v-show="logsExpanded" class="log-body" data-testid="log-panel">
        <VirtualLogList :items="executionStore.filteredLogs" height="100%" />
        <div v-if="executionStore.filteredLogs.length === 0" class="log-empty">{{ t('execution.noLogs') }}</div>
      </div>
    </v-card>

    <StartRunDialog v-model="showStartDialog" />
    </template>
  </v-container>
</template>

<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import StartRunDialog from '@/components/StartRunDialog.vue';
import PageHeader from '@/components/PageHeader.vue';
import VirtualLogList from '@/components/VirtualLogList.vue';
import ResultTableView from '@/components/ResultTableView.vue';
import { useExecutionStore } from '@/stores/execution';
import { useSettingsStore } from '@/stores/settings';
import { notify } from '@/notifications';
import { formatDurationMs } from '@/utils/duration';
import {
  columnTextAlign,
  isVerdictColumn,
  legacyRowCell,
  parseExecutionVerdict,
  resultCellText,
  selectMainResultSchema
} from '@/utils/executionResultPresentation';
import type { ExecutionStepResult, ExecutionStepRun, ResultCell, ResultDisplayColumn, TestItem } from '@/types/execution';

const executionStore = useExecutionStore();
const settingsStore = useSettingsStore();
const { t } = useI18n();
const requiresExecutionLogin = computed(() =>
  executionStore.accessMode !== 'LocalTrusted' && !executionStore.authenticated);
const canLogout = computed(() =>
  executionStore.accessMode === 'RemoteAuthenticated' && executionStore.authenticated);
function submitExecutionLogin() {
  void executionStore.login();
}
function retryExecutionConnection() {
  void executionStore.connect();
}
function onLogoutExecution() {
  executionStore.logout();
}
const showStartDialog = ref(false);
const autoscroll = ref(true);
const logsExpanded = ref(true);
const executionLogHeight = ref(170);
let executionResizeStartY = 0;
let executionResizeStartHeight = 170;
const resultTable = ref<any>(null);
const nowMs = ref(Date.now());
let durationTimer: ReturnType<typeof setInterval> | null = null;

interface TestResultRow {
  key: string;
  index: number | null;
  stepName: string;
  depth: number;
  isLeaf: boolean;
  isFirst: boolean;
  status: TestItem['status'];
  resultName: string;
  result: string;
  low: string;
  high: string;
  unit: string;
  verdict: TestItem['status'] | '';
  duration: string;
  timestamp: string;
  /** Key of the underlying measurement result (v2 keys are `v2:<resultId>:<index>`). */
  resultKey?: string;
}

const mainSchema = computed(() => selectMainResultSchema(executionStore.resultTables));
const mainTableIds = computed(() => mainSchema.value.mainTableIds);

const defaultLegacyColumns = computed<ResultDisplayColumn[]>(() => [
  { key: 'name', title: t('execution.resultName'), valueKind: 'Text', role: 'Name' },
  { key: 'value', title: t('execution.result'), valueKind: 'Unknown', role: 'Value' },
  { key: 'low', title: t('execution.low'), valueKind: 'Text', role: 'LowerLimit' },
  { key: 'high', title: t('execution.high'), valueKind: 'Text', role: 'UpperLimit' },
  { key: 'unit', title: t('execution.unit'), valueKind: 'Text', role: 'Unit' },
  { key: 'verdict', title: t('execution.verdict'), valueKind: 'Text', role: 'Verdict' }
]);

const mainColumns = computed<ResultDisplayColumn[]>(() =>
  mainSchema.value.columns.length > 0
    ? mainSchema.value.columns
    : (executionStore.defaultResultDisplay?.columns.length ?? 0) > 0
      ? executionStore.defaultResultDisplay!.columns
      : defaultLegacyColumns.value
);

/** Tables whose schema is not the main Measurement schema render in generic per-table views. */
const extraResultTables = computed(() =>
  executionStore.resultTables.filter((table) => !mainTableIds.value.has(table.resultId))
);

const testRows = computed<TestResultRow[]>(() => {
  const rows: TestResultRow[] = [];
  const knownStepIds = new Set(executionStore.testItems.map((item) => item.stepId));
  const mainIds = mainTableIds.value;
  // Semantic measurements always feed latestResult/resultCount/finalVerdict, but
  // only rows belonging to the main Measurement schema are drawn in the compact
  // main table. Other schemas keep their own generic view.
  const displayResults = executionStore.stepResults.filter((result) => {
    if (!result.key.startsWith('v2:')) return true;
    const separator = result.key.lastIndexOf(':');
    if (separator <= 3) return true;
    return mainIds.has(result.key.slice(3, separator));
  });
  const runsByStep = new Map<string, ExecutionStepRun[]>();
  for (const run of executionStore.stepRuns) {
    if (!run.stepId) continue;
    const list = runsByStep.get(run.stepId) ?? [];
    list.push(run);
    runsByStep.set(run.stepId, list);
  }

  // Plans exported from some legacy tools can contain more than one Step with
  // the same GUID. Assign each run to one plan occurrence instead of attaching
  // every run to the first matching row (which duplicated all results).
  const stepTotals = new Map<string, number>();
  for (const item of executionStore.testItems)
    stepTotals.set(item.stepId, (stepTotals.get(item.stepId) ?? 0) + 1);
  const stepOccurrences = new Map<string, number>();

  executionStore.testItems.forEach((item, index) => {
    const occurrence = stepOccurrences.get(item.stepId) ?? 0;
    stepOccurrences.set(item.stepId, occurrence + 1);
    const duplicateStep = (stepTotals.get(item.stepId) ?? 0) > 1;
    const allResults = displayResults.filter((result) => result.stepId === item.stepId);
    const allRuns = runsByStep.get(item.stepId) ?? [];
    const occurrenceRun = duplicateStep ? allRuns[occurrence] : null;
    const runs = duplicateStep ? (occurrenceRun ? [occurrenceRun] : []) : allRuns;
    const results = duplicateStep
      ? (occurrenceRun
        ? allResults.filter((result) => result.stepRunId === occurrenceRun.stepRunId)
        : allResults.filter((result) => !result.stepRunId))
      : displayResults.filter((result) =>
        (!!result.stepId && result.stepId === item.stepId) || (!result.stepId && result.step === item.name));
    const terminalVerdict = item.status !== 'Idle' && item.status !== 'Running' && item.status !== 'NotSet' ? item.status : '';

    if (runs.length === 0) {
      const duration = formatDurationMs(item.durationMs);
      if (results.length === 0) {
        rows.push({
          key: `step:${item.stepId || index}`,
          index: index + 1,
          stepName: item.name,
          depth: item.depth,
          isLeaf: item.isLeaf,
          isFirst: true,
          status: item.status,
          resultName: '',
          result: '',
          low: '',
          high: '',
          unit: '',
          verdict: terminalVerdict,
          duration,
          timestamp: ''
        });
        return;
      }
      results.forEach((result, resultIndex) => {
        rows.push({
          key: result.key,
          index: resultIndex === 0 ? index + 1 : null,
          stepName: resultIndex === 0 ? item.name : '',
          depth: item.depth,
          isLeaf: item.isLeaf,
          isFirst: resultIndex === 0,
          status: item.status,
          resultName: result.resultName,
          result: result.result,
          low: result.low === '--' ? '' : result.low,
          high: result.high === '--' ? '' : result.high,
          unit: result.unit,
          verdict: result.verdict === 'NotSet' ? terminalVerdict : result.verdict,
          duration: resultIndex === 0 ? duration : '',
          timestamp: result.timestamp
          ,resultKey: result.key
        });
      });
      return;
    }

    for (const run of runs) {
      const runResults = results.filter((result) => result.stepRunId === run.stepRunId);
      const elapsedMs = run.status === 'Running' && run.startedAtMs !== null
        ? Math.max(0, nowMs.value - run.startedAtMs)
        : 0;
      // Sub-second steps only get a duration when they finish. Longer-running
      // steps tick once per second, in whole seconds.
      const liveDuration = elapsedMs >= 1000 ? Math.floor(elapsedMs / 1000) * 1000 : null;
      const runDuration = formatDurationMs(
        liveDuration ?? run.durationMs ?? (run.status !== 'Running' ? item.durationMs : null)
      );
      const runVerdict = run.status !== 'Idle' && run.status !== 'Running' && run.status !== 'NotSet' ? run.status : '';
      if (runResults.length === 0) {
        rows.push({
          key: `run:${run.stepRunId}`,
          index: index + 1,
          stepName: item.name,
          depth: item.depth,
          isLeaf: item.isLeaf,
          isFirst: true,
          status: run.status,
          resultName: '',
          result: '',
          low: '',
          high: '',
          unit: '',
          verdict: runVerdict,
          duration: runDuration,
          timestamp: ''
        });
        continue;
      }
      runResults.forEach((result, resultIndex) => {
        rows.push({
          key: `run:${run.stepRunId}:${result.key}`,
          index: resultIndex === 0 ? index + 1 : null,
          stepName: resultIndex === 0 ? item.name : '',
          depth: item.depth,
          isLeaf: item.isLeaf,
          isFirst: resultIndex === 0,
          status: run.status,
          resultName: result.resultName,
          result: result.result,
          low: result.low === '--' ? '' : result.low,
          high: result.high === '--' ? '' : result.high,
          unit: result.unit,
          verdict: result.verdict === 'NotSet' ? runVerdict : result.verdict,
          duration: resultIndex === 0 ? runDuration : '',
          timestamp: result.timestamp
          ,resultKey: result.key
        });
      });
    }

    // Results that arrive without a matching StepStarted event are still shown.
    const orphanRunResults = results.filter((result) => !result.stepRunId || !runs.some((run) => run.stepRunId === result.stepRunId));
    orphanRunResults.forEach((result) => {
      rows.push({
        key: `result:${result.key}`,
        index: null,
        stepName: item.name,
        depth: item.depth,
        isLeaf: item.isLeaf,
        isFirst: true,
        status: item.status,
        resultName: result.resultName,
        result: result.result,
        low: result.low === '--' ? '' : result.low,
        high: result.high === '--' ? '' : result.high,
        unit: result.unit,
        verdict: result.verdict === 'NotSet' ? terminalVerdict : result.verdict,
        duration: '',
        timestamp: result.timestamp
        ,resultKey: result.key
      });
    });
  });

  // Results whose step is not in the imported plan (for example a step that reports before
  // PlanLoaded) are still shown so no measurement is silently lost.
  displayResults
    .filter((result) => !result.stepId || !knownStepIds.has(result.stepId))
    .forEach((result) => {
      rows.push({
        key: `orphan:${result.key}`,
        index: null,
        stepName: result.step,
        depth: 0,
        isLeaf: true,
        isFirst: true,
        status: result.verdict,
        resultName: result.resultName,
        result: result.result,
        low: result.low === '--' ? '' : result.low,
        high: result.high === '--' ? '' : result.high,
        unit: result.unit,
        verdict: result.verdict,
        duration: '',
        timestamp: result.timestamp
        ,resultKey: result.key
      });
    });

  return rows;
});

const testProgressText = computed(() => !executionStore.summary
  ? t('execution.noRunStarted')
  : executionStore.totalTestCases === null
    ? t('execution.executedCasesUnknown', { completed: executionStore.completedTestCases })
    : t('execution.executedCases', { completed: executionStore.completedTestCases, total: executionStore.totalTestCases }));

const elapsedText = computed(() => {
  const total = executionStore.elapsedSeconds;
  const minutes = Math.floor(total / 60).toString().padStart(2, '0');
  const seconds = (total % 60).toString().padStart(2, '0');
  return `${minutes}:${seconds}`;
});

const summaryStatus = computed(() => {
  if (executionStore.startupStatus === 'error') return { text: 'error', className: 'error-verdict' };
  if (executionStore.startupStatus === 'loading') return { text: 'loading', className: 'loading-verdict' };
  const verdict = executionStore.finalVerdict ?? executionStore.summary?.verdict ?? 'NotSet';
  return { text: verdictText(verdict), className: `${verdict.toLowerCase()}-verdict` };
});

const showWatermark = computed(() => {
  if (!executionStore.summary || executionStore.running || executionStore.startupStatus !== 'idle') return false;
  const verdict = executionStore.finalVerdict ?? executionStore.summary.verdict;
  return verdict === 'Pass' || verdict === 'Fail' || verdict === 'Abort' || verdict === 'Inconclusive';
});

const watermarkVerdict = computed(() => executionStore.finalVerdict ?? executionStore.summary?.verdict ?? 'Pass');
const watermarkText = computed(() => verdictText(watermarkVerdict.value));
const watermarkClass = computed(() => `${watermarkVerdict.value.toLowerCase()}-watermark`);

function syncDurationTimer() {
  if (durationTimer !== null) {
    clearInterval(durationTimer);
    durationTimer = null;
  }
  if (!executionStore.running) return;
  nowMs.value = Date.now();
  durationTimer = setInterval(() => {
    nowMs.value = Date.now();
  }, 1000);
}

watch(() => executionStore.running, syncDurationTimer, { immediate: true });

const runningRowKey = computed(() => {
  let deepest: TestResultRow | null = null;
  for (const row of testRows.value) {
    if (row.status !== 'Running') continue;
    if (!deepest || row.depth >= deepest.depth) deepest = row;
  }
  return deepest?.key ?? '';
});

watch([() => executionStore.stepResults.length, () => executionStore.currentStepId, runningRowKey], async () => {
  if (!autoscroll.value) return;
  await nextTick();
  const table = resultTable.value?.$el.querySelector('.v-table__wrapper') as HTMLElement | null;
  if (!table) return;
  const runningRows = Array.from(table.querySelectorAll<HTMLElement>('tr.running-row'));
  let running: HTMLElement | undefined;
  for (const candidate of runningRows) {
    const depth = Number(candidate.dataset.depth ?? '0');
    if (!running || depth >= Number(running.dataset.depth ?? '0')) running = candidate;
  }
  if (running) {
    table.scrollTop = Math.max(0, running.offsetTop - table.clientHeight / 2 + running.clientHeight / 2);
  } else if (executionStore.running) {
    table.scrollTop = table.scrollHeight;
  }
});

watch(() => executionStore.lastError, (message) => {
  if (!message) return;
  // A remote 401 switches to the compact login card. Never overlay that
  // transition with a raw API error (or a stale error from the old session).
  if (executionStore.accessMode === 'RemoteAuthenticated' && !executionStore.authenticated) return;
  notify('error', message);
});



function startLogResize(event: PointerEvent) {
  if (event.button !== 0) return;
  executionResizeStartY = event.clientY;
  executionResizeStartHeight = executionLogHeight.value;
  window.addEventListener('pointermove', onLogResize);
  window.addEventListener('pointerup', stopLogResize, { once: true });
  event.preventDefault();
}

function onLogResize(event: PointerEvent) {
  const next = executionResizeStartHeight - (event.clientY - executionResizeStartY);
  executionLogHeight.value = Math.max(80, Math.min(window.innerHeight - 260, next));
}

function stopLogResize() {
  window.removeEventListener('pointermove', onLogResize);
}

/** Resolve the v2 display row for a main-table transport key (`v2:<resultId>:<index>`). */
function v2DisplayRow(resultKey?: string): Record<string, ResultCell> | null {
  if (!resultKey || !resultKey.startsWith('v2:')) return null;
  const separator = resultKey.lastIndexOf(':');
  if (separator <= 3) return null;
  const resultId = resultKey.slice(3, separator);
  const index = Number(resultKey.slice(separator + 1));
  if (!Number.isInteger(index) || index < 0) return null;
  const table = executionStore.resultTables.find((candidate) => candidate.resultId === resultId);
  return table?.display.rows[index] ?? null;
}

function mainCell(row: TestResultRow, column: ResultDisplayColumn): ResultCell {
  const displayRow = v2DisplayRow(row.resultKey);
  if (displayRow && Object.prototype.hasOwnProperty.call(displayRow, column.key)) {
    return displayRow[column.key] ?? { kind: 'Null' };
  }
  // Legacy rows (and v2 rows whose display snapshot lacks a column) fall back
  // to the measurement fields that were already projected for this row.
  const pseudo = {
    key: row.resultKey ?? row.key,
    stepId: '',
    stepRunId: '',
    step: row.stepName,
    resultName: row.resultName,
    result: row.result,
    low: row.low || '--',
    high: row.high || '--',
    unit: row.unit,
    timestamp: row.timestamp,
    duration: '--',
    verdict: (row.verdict || 'NotSet') as ExecutionStepResult['verdict']
  } as ExecutionStepResult;
  return legacyRowCell(pseudo, column, row.verdict || 'NotSet');
}

function mainCellText(row: TestResultRow, column: ResultDisplayColumn) {
  const text = resultCellText(mainCell(row, column), '—');
  if (
    isVerdictColumn(column) &&
    parseExecutionVerdict(text) === 'NotSet' &&
    row.verdict &&
    row.verdict !== 'NotSet'
  ) {
    // Keep the existing behavior: a step that already finished can still show
    // its terminal verdict when a measurement itself carried no verdict.
    return row.verdict;
  }
  return text;
}

function mainCellVerdict(row: TestResultRow, column: ResultDisplayColumn) {
  const verdict = parseExecutionVerdict(mainCellText(row, column));
  return verdict;
}

function verdictText(verdict: string) {
  switch (verdict) {
    case 'Pass': return t('execution.pass');
    case 'Fail': return t('execution.fail');
    case 'Abort': return t('execution.abort');
    case 'Inconclusive': return t('execution.inconclusive');
    case 'Running': return t('execution.running');
    default: return t('execution.notSet');
  }
}

function statusColor(status: TestItem['status'] | '') {
  if (status === 'Pass') return 'success';
  if (status === 'Fail') return 'error';
  if (status === 'Abort') return 'warning';
  if (status === 'Inconclusive') return 'secondary';
  if (status === 'Running') return 'primary';
  return 'default';
}

function rowClass(row: TestResultRow) {
  if (row.status === 'Running') return 'running-row';
  if (row.status === 'Pass') return 'pass-row';
  if (row.status === 'Fail') return 'fail-row';
  if (row.status === 'Abort') return 'abort-row';
  if (row.status === 'Inconclusive') return 'inconclusive-row';
  return 'idle-row';
}

async function onStopRun() {
  executionStore.lastError = '';
  try {
    await executionStore.stopRun();
  } catch (reason) {
    if (executionStore.accessMode === 'RemoteAuthenticated' && !executionStore.authenticated) return;
    executionStore.lastError = reason instanceof Error ? reason.message : String(reason);
  }
}

async function retryPendingStart() {
  executionStore.lastError = '';
  try {
    await executionStore.retryPendingStart();
  } catch (reason) {
    // Startup errors are rendered inline above the progress bar. Avoid a second,
    // global snackbar that would cover that same error and its Retry action.
    if (executionStore.accessMode === 'RemoteAuthenticated' && !executionStore.authenticated) return;
    if (!executionStore.startupError) executionStore.lastError = reason instanceof Error ? reason.message : String(reason);
  }
}

onMounted(() => {
  void executionStore.connect();
});

onUnmounted(() => {
  stopLogResize();
  if (durationTimer !== null) {
    clearInterval(durationTimer);
    durationTimer = null;
  }
  executionStore.cancelPending();
});
</script>

<style scoped>
.execution-root {
  background: rgb(var(--v-theme-background));
  color: #0f172a;
  /* Fill the area above the fixed footer so the measurement table takes all
     remaining height and the log panel sits directly above the footer. */
  height: calc(100vh - 24px);
  min-height: 0;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.top-strip,
.operator-panel,
.summary-panel,
.connection-alert {
  flex: 0 0 auto;
}

.top-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  row-gap: 4px;
  background: linear-gradient(90deg, rgb(var(--v-theme-primary)) 0%, rgb(var(--v-theme-secondary)) 65%, rgb(var(--v-theme-primary)) 100%);
  color: #f8fbff;
  border: 1px solid rgba(0, 0, 0, .18);
  min-height: 36px;
  padding: 0 10px;
}

.status-line {
  font-size: 13px;
  font-weight: 600;
  text-transform: capitalize;
}

.status-sep {
  margin: 0 8px;
  opacity: 0.7;
}

.strip-actions {
  display: flex;
  gap: 4px;
}

.strip-btn {
  color: #f8fbff;
  text-transform: none;
}

.operator-panel {
  border: 1px solid #9ac27f;
}

.execution-progress {
  display: flex;
  flex: 1 1 420px;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px 24px;
  color: #1d3561;
}

.elapsed-time {
  font-size: 16px;
  font-variant-numeric: tabular-nums;
}

.case-progress {
  flex: 1 1 220px;
  max-width: 460px;
}

.progress-status {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
  min-height: 20px;
}

.startup-status-text {
  flex-shrink: 0;
  font-size: 13px;
  font-weight: 600;
  letter-spacing: 0.02em;
  color: #1d3561;
}

.startup-status-error,
.startup-error-detail {
  color: #b91c1c;
}

.startup-error-detail {
  flex: 1 1 auto;
  min-width: 0;
  font-size: 12px;
  line-height: 18px;
}

.startup-retry-btn {
  margin-inline-start: 2px;
}

.op-btn {
  text-transform: none;
}

.summary-panel {
  border: 1px solid #9ac27f;
  background: #dff4cf;
}

.summary-panel :deep(.v-card-text) {
  padding: 8px 12px;
}

.summary-grid {
  display: grid;
  grid-template-columns: 1.2fr 1.2fr 1fr 0.8fr 0.8fr 0.7fr 0.9fr;
  gap: 6px;
  align-items: center;
}

.summary-label {
  font-size: 11px;
  line-height: 1.2;
  color: #29572f;
}

.summary-value {
  font-size: 14px;
  line-height: 1.25;
  font-weight: 600;
  color: #143d1f;
}

.summary-value-lg {
  font-size: 22px;
  line-height: 1.15;
  font-weight: 400;
  color: #106560;
}

.verdict-cell {
  display: flex;
  flex-direction: column;
  justify-content: center;
}

.final-verdict {
  font-size: clamp(18px, 2vw, 26px);
  line-height: 1.1;
  font-weight: 800;
  text-align: center;
  padding: 4px 8px;
  border: 2px solid currentColor;
}

.pass-verdict { background: #166534; color: #ffffff; }
.fail-verdict { background: #b91c1c; color: #ffffff; }
.error-verdict { background: #b91c1c; color: #ffffff; }
.abort-verdict { background: #fbbf24; color: #422006; }
.inconclusive-verdict { background: #64748b; color: #ffffff; }
.running-verdict { background: #dbeafe; color: #1e3a8a; }
.loading-verdict { background: #dbeafe; color: #1e3a8a; }
.idle-verdict { background: #e2e8f0; color: #334155; }

.workspace {
  display: flex;
  flex-direction: column;
  gap: 8px;
  flex: 1 1 0;
  min-height: 0;
  overflow: hidden;
}

.execution-splitter {
  flex: 0 0 7px;
  margin-top: 6px;
  cursor: row-resize;
  border-top: 1px solid #cbd5e1;
  border-bottom: 1px solid #cbd5e1;
  background: #eef4fb;
}

.execution-splitter:hover {
  background: #dbeafe;
}

.merged-panel {
  border: 1px solid #99c57f;
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  min-height: 0;
}

.log-panel {
  border: 1px solid #99c57f;
  display: flex;
  flex: 0 0 auto;
  flex-direction: column;
  min-height: 0;
  overflow: hidden;
}

.panel-title {
  background: rgb(var(--v-theme-primary));
  color: #ffffff;
  font-size: 14px;
  min-height: 38px;
}

.items-table-wrap {
  position: relative;
  flex: 1 1 auto;
  min-height: 0;
}

.extra-result-tables {
  flex: 0 0 auto;
  max-height: 38%;
  overflow: auto;
  border-top: 1px solid #9fb4d5;
}

.extra-table-title {
  font-weight: 700;
}

.extra-table-meta {
  margin-left: 8px;
  font-size: 12px;
  color: #475569;
}

/*
 * Vuetify's `v-table` header selector is more specific than a plain scoped
 * `.numeric-col` class on the slotted `<th>`.  Keep header and numeric body
 * cells on the same edge even when a configured column is omitted and the
 * remaining numeric columns grow to fill the available width.
 */
.result-table :deep(th.numeric-col),
.result-table :deep(td.numeric-cell) {
  text-align: right;
}

.merged-table {
  height: 100%;
}

.merged-table :deep(.v-table__wrapper) {
  height: 100%;
  overflow: auto;
}

.result-table :deep(th) {
  background: #f8fbff;
  color: #1e3357;
  font-weight: 700;
  border-bottom: 1px solid #9fb4d5;
  white-space: nowrap;
}

.result-table :deep(td) {
  border-bottom: 1px dashed #a0adc6;
  white-space: nowrap;
}

.index-col {
  width: 42px;
}

.step-col {
  min-width: 150px;
}

.step-name {
  font-weight: 700;
  min-width: 150px;
  position: relative;
}

.step-name.parent-step {
  color: #1e3a8a;
  font-style: italic;
}

.step-index {
  color: #64748b;
  font-weight: 400;
}

.step-spinner {
  margin-left: 8px;
  vertical-align: middle;
}

.result-value {
  font-weight: 600;
}

.running-row {
  background: #dbeafe !important;
  box-shadow: inset 4px 0 0 #2563eb;
}

.pass-row { background: #dcfce7; color: #14532d; }
.fail-row { background: #fee2e2; color: #7f1d1d; }
.abort-row { background: #fef3c7; color: #78350f; }
.inconclusive-row { background: #e2e8f0; color: #334155; }
.idle-row { background: #ffffff; color: #1e293b; }
.notset-row { background: #f1f5f9; color: #334155; }

.empty-row {
  text-align: center;
  color: #64748b;
  padding: 24px 0 !important;
}

.watermark {
  position: absolute;
  inset: 40px 0 0 0;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: clamp(64px, 9vw, 132px);
  font-weight: 900;
  letter-spacing: 0.08em;
  pointer-events: none;
  opacity: 0.55;
  text-shadow: 0 3px 10px rgba(0, 0, 0, 0.18);
  background: rgba(255, 255, 255, 0.55);
}

.pass-watermark { color: #15803d; border: 10px solid #15803d; }
.fail-watermark { color: #b91c1c; border: 10px solid #b91c1c; }
.abort-watermark { color: #a16207; border: 10px solid #eab308; }
.inconclusive-watermark { color: #64748b; border: 10px solid #94a3b8; }

.result-table :deep(.v-table__wrapper) {
  overflow: auto;
}

.log-panel {
  background: #0b1220;
  color: #dbeafe;
}

.log-togglebar {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  gap: 10px;
  min-height: 38px;
  padding: 0 10px;
  background: #111c33;
  border-bottom: 1px solid #1e2d4a;
}

.log-toggle-btn {
  color: #dbeafe;
  text-transform: none;
  letter-spacing: 0.01em;
}

.log-toggle-icon {
  transition: transform 180ms ease;
}

.log-title {
  font-size: 14px;
  font-weight: 700;
  color: #ffffff;
}

.log-level-label {
  color: #93a8c9;
}

.log-body {
  flex: 1 1 0;
  min-height: 0;
  overflow: hidden;
  padding: 0;
}

.log-line {
  display: flex;
  gap: 8px;
  white-space: pre-wrap;
  word-break: break-word;
  padding: 1px 0;
  content-visibility: auto;
  contain-intrinsic-size: 0 18px;
}

.log-time { color: #7f93b5; min-width: 62px; }
.log-level { min-width: 74px; font-weight: 700; }
.log-message { flex: 1; }

.log-trace .log-level { color: #94a3b8; }
.log-debug .log-level { color: #7dd3fc; }
.log-information .log-level { color: #86efac; }
.log-warning .log-level { color: #fbbf24; }
.log-error .log-level,
.log-critical .log-level { color: #fca5a5; }

.log-error .log-message,
.log-critical .log-message { color: #fecaca; }

.log-empty {
  color: #64748b;
  padding: 12px;
}

@media (max-width: 1100px) {
  .summary-grid {
    grid-template-columns: repeat(3, minmax(150px, 1fr));
  }
}

@media (max-width: 760px) {
  .summary-grid {
    grid-template-columns: repeat(2, minmax(140px, 1fr));
  }
}
</style>
