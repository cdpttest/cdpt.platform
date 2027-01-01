<template>
  <v-dialog :model-value="modelValue" max-width="820" @update:model-value="(value: boolean) => emit('update:modelValue', value)">
    <v-card>
      <v-card-title class="d-flex align-center">
        <span>{{ t('dev.selectOutput') }}</span>
        <v-spacer />
        <v-btn icon variant="text" size="small" @click="emit('update:modelValue', false)">
          <v-icon>mdi-close</v-icon>
        </v-btn>
      </v-card-title>
      <v-card-subtitle v-if="inputLabel">{{ inputLabel }}</v-card-subtitle>
      <v-card-text>
        <v-text-field
          v-model="search"
          :placeholder="t('dev.searchOutputs')"
          prepend-inner-icon="mdi-magnify"
          variant="outlined"
          density="compact"
          hide-details
          class="mb-3"
        />
        <v-progress-linear v-if="loading" indeterminate color="primary" class="mb-3" />
        <v-alert v-if="error" type="error" variant="tonal" density="compact" class="mb-3">{{ error }}</v-alert>
        <div v-if="!loading && !filtered.length" class="text-medium-emphasis text-body-2 py-6 text-center">
          {{ t('dev.noCompatibleOutputs') }}
        </div>
        <v-list v-else density="compact" class="output-list">
          <template v-for="group in groups" :key="group.path">
            <v-list-subheader class="output-group">
              <v-icon size="15" class="mr-1">mdi-file-tree-outline</v-icon>
              {{ scopeLabel(group.path) }}
            </v-list-subheader>
            <v-list-item
              v-for="output in group.items"
              :key="`${output.stepId}|${output.member}`"
              @click="select(output)"
            >
              <template #prepend>
                <v-icon color="teal" size="20">mdi-export-variant</v-icon>
              </template>
              <v-list-item-title>
                {{ output.displayName }}
                <span class="text-medium-emphasis text-caption ml-2">{{ output.stepPath }}</span>
              </v-list-item-title>
              <v-list-item-subtitle>
                {{ output.typeName }}
                <span v-if="output.availability"> · {{ output.availability }}</span>
                <span v-if="output.reason" class="text-warning"> · {{ output.reason }}</span>
              </v-list-item-subtitle>
            </v-list-item>
          </template>
        </v-list>
        <div v-if="hiddenCount" class="text-caption text-medium-emphasis mt-2">
          {{ t('dev.hiddenOutputs', { count: hiddenCount }) }}
        </div>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" @click="emit('update:modelValue', false)">{{ t('dev.close') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import type { AuthoringAvailableOutput } from '@/types/authoring';

const props = defineProps<{
  modelValue: boolean;
  outputs: AuthoringAvailableOutput[];
  inputLabel?: string;
  error?: string;
  loading?: boolean;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  selected: [output: AuthoringAvailableOutput];
}>();

const { t } = useI18n();
const search = ref('');

watch(() => props.modelValue, (open) => {
  if (open) search.value = '';
});

const filtered = computed(() => {
  const needle = search.value.trim().toLowerCase();
  const compatible = props.outputs.filter((output) => output.compatible);
  const items = needle
    ? compatible.filter((output) =>
        `${output.stepPath} ${output.displayName} ${output.member} ${output.typeName}`.toLowerCase().includes(needle))
    : compatible;
  return [...items].sort((left, right) =>
    left.stepPath.localeCompare(right.stepPath)
    || left.displayName.localeCompare(right.displayName));
});

const groups = computed(() => {
  const byPath = new Map<string, AuthoringAvailableOutput[]>();
  for (const output of filtered.value) {
    const path = output.scopePath || 'TestPlan';
    const items = byPath.get(path) ?? [];
    items.push(output);
    byPath.set(path, items);
  }
  return [...byPath.entries()]
    .sort(([left], [right]) => left.localeCompare(right))
    .map(([path, items]) => ({ path, items }));
});

const hiddenCount = computed(() => props.outputs.filter((output) => !output.compatible).length);

function scopeLabel(path: string) {
  return path === 'TestPlan' ? t('dev.testPlan') : path;
}

function select(output: AuthoringAvailableOutput) {
  if (!output.compatible) return;
  emit('selected', output);
  emit('update:modelValue', false);
}
</script>

<style scoped>
.output-list {
  max-height: 48vh;
  overflow-y: auto;
  border: 1px solid #dbe5f1;
  border-radius: 6px;
}
.output-group {
  min-height: 28px;
  font-weight: 600;
  color: #546e7a;
}
</style>
