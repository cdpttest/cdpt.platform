<script setup lang="ts">
import { useI18n } from 'vue-i18n';
import type { ResultCell, ResultDisplayColumn } from '@/types/execution';
import {
  columnTextAlign,
  isVerdictColumn,
  parseExecutionVerdict,
  resultCellText,
} from '@/utils/executionResultPresentation';

const props = defineProps<{
  columns: ResultDisplayColumn[];
  rows: Record<string, ResultCell>[];
}>();

const { t } = useI18n();

function cellText(row: Record<string, ResultCell>, key: string): string {
  return resultCellText(row[key], '—');
}

function align(column: ResultDisplayColumn): string {
  return columnTextAlign(column) === 'right' ? 'text-right' : 'text-left';
}

function verdictColor(text: string): string {
  switch (parseExecutionVerdict(text)) {
    case 'Pass':
      return 'success';
    case 'Fail':
      return 'error';
    case 'Abort':
      return 'warning';
    case 'Inconclusive':
      return 'secondary';
    default:
      return 'default';
  }
}

function verdictLabel(text: string): string {
  switch (parseExecutionVerdict(text)) {
    case 'Pass':
      return t('execution.pass');
    case 'Fail':
      return t('execution.fail');
    case 'Abort':
      return t('execution.abort');
    case 'Inconclusive':
      return t('execution.inconclusive');
    case 'NotSet':
      return t('execution.notSet');
    default:
      return text;
  }
}
</script>

<template>
  <div class="result-table-view" data-testid="result-table-view">
    <v-table density="compact" class="result-table-view__table">
      <thead>
        <tr>
          <th
            v-for="column in props.columns"
            :key="column.key"
            class="result-table-view__header"
            :class="align(column)"
            :data-column-key="column.key"
            :title="column.unit ? `${column.title || column.key} (${column.unit})` : (column.title || column.key)"
          >
            {{ column.title || column.key }}
          </th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="(row, rowIndex) in props.rows" :key="rowIndex" data-testid="result-table-row">
          <td
            v-for="column in props.columns"
            :key="column.key"
            class="result-table-view__cell"
            :class="align(column)"
            :data-column-key="column.key"
            :title="cellText(row, column.key)"
          >
            <template v-if="isVerdictColumn(column)">
              <v-chip
                v-if="cellText(row, column.key) && cellText(row, column.key) !== '—'"
                size="x-small"
                :color="verdictColor(cellText(row, column.key))"
                variant="flat"
              >
                {{ verdictLabel(cellText(row, column.key)) }}
              </v-chip>
              <span v-else>—</span>
            </template>
            <template v-else>{{ cellText(row, column.key) }}</template>
          </td>
        </tr>
        <tr v-if="props.rows.length === 0">
          <td :colspan="Math.max(props.columns.length, 1)" class="result-table-view__empty">—</td>
        </tr>
      </tbody>
    </v-table>
  </div>
</template>

<style scoped>
.result-table-view {
  width: 100%;
  overflow-x: auto;
}

.result-table-view__table {
  background: transparent;
}

.result-table-view__header {
  font-size: 12px;
  font-weight: 600;
  white-space: nowrap;
}

.result-table-view__cell {
  font-size: 12.5px;
  white-space: nowrap;
  max-width: 420px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.result-table-view__empty {
  text-align: center;
  color: rgba(var(--v-theme-on-surface), 0.55);
}
</style>
