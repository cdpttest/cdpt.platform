<template>
  <v-dialog :model-value="modelValue" max-width="1040" scrollable @update:model-value="close">
    <v-card class="parameter-manager">
      <v-card-title class="d-flex align-center">
        {{ t('dev.parameterManager') }}
        <v-spacer />
        <v-btn icon variant="text" size="small" @click="close(false)">
          <v-icon>mdi-close</v-icon>
        </v-btn>
      </v-card-title>
      <v-divider />
      <v-card-text class="parameter-manager-body">
        <v-row dense>
          <v-col cols="12" md="4" class="parameter-list-column">
            <v-text-field
              v-model="search"
              prepend-inner-icon="mdi-magnify"
              :label="t('dev.searchParameters')"
              density="compact"
              variant="outlined"
              hide-details
              class="mb-2"
            />
            <v-list density="compact" nav class="parameter-list">
              <v-list-item
                v-for="parameter in filteredParameters"
                :key="keyOf(parameter)"
                :active="keyOf(parameter) === selectedKey"
                @click="select(parameter)"
              >
                <v-list-item-title>{{ parameter.displayName }}</v-list-item-title>
                <v-list-item-subtitle>{{ parameter.name }}</v-list-item-subtitle>
                <template #append>
                  <v-chip size="x-small" variant="tonal">{{ parameter.scopeKind === 'plan' ? t('dev.testPlan') : parameter.scopeName }}</v-chip>
                </template>
              </v-list-item>
            </v-list>
            <div v-if="filteredParameters.length === 0" class="text-caption text-medium-emphasis pa-3">
              {{ t('dev.noParameters') }}
            </div>
          </v-col>
          <v-col cols="12" md="8">
            <template v-if="selected">
              <div class="d-flex align-center mb-2">
                <div>
                  <div class="text-subtitle-1 font-weight-bold">{{ selected.displayName }}</div>
                  <div class="text-caption text-medium-emphasis">{{ selected.name }}</div>
                </div>
                <v-spacer />
                <v-chip size="small" variant="tonal" class="mr-2">{{ selected.typeName }}</v-chip>
                <v-btn color="error" variant="text" size="small" prepend-icon="mdi-delete" @click="confirmDelete = true">
                  {{ t('dev.delete') }}
                </v-btn>
              </div>
              <v-text-field
                v-model="valueDraft"
                :label="t('dev.parameterValue')"
                density="compact"
                variant="outlined"
                :readonly="!selected.writable"
                @keydown.enter.prevent="saveValue"
              >
                <template #append>
                  <v-btn
                    size="small"
                    variant="text"
                    color="primary"
                    :disabled="!selected.writable || valueDraft === (selected.value ?? '')"
                    :loading="saving"
                    @click="saveValue"
                  >
                    {{ t('dev.save') }}
                  </v-btn>
                </template>
              </v-text-field>
              <v-alert v-if="error" type="error" density="compact" variant="tonal" class="mt-3">{{ error }}</v-alert>

              <div class="text-caption text-medium-emphasis mt-4 mb-1">
                {{ t('dev.parameterScope') }}: {{ selected.scopePath || selected.scopeName }}
              </div>
              <div class="text-subtitle-2 mt-4 mb-1">{{ t('dev.parameterBindings') }}</div>
              <v-table density="compact" class="parameter-bindings">
                <thead>
                  <tr>
                    <th>{{ t('dev.step') }}</th>
                    <th>{{ t('dev.member') }}</th>
                    <th>{{ t('dev.value') }}</th>
                    <th class="text-right">{{ t('dev.actions') }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="binding in selected.bindings" :key="`${binding.stepId}:${binding.member}`">
                    <td>
                      <div>{{ binding.stepName }}</div>
                      <div class="text-caption text-medium-emphasis">{{ binding.stepPath }}</div>
                    </td>
                    <td>{{ binding.displayName }}</td>
                    <td class="text-caption">{{ binding.value ?? '—' }}</td>
                    <td class="text-right text-no-wrap">
                      <v-btn icon size="x-small" variant="text" :title="t('dev.locateStep')" @click="emit('locate', binding)">
                        <v-icon size="16">mdi-crosshairs-gps</v-icon>
                      </v-btn>
                      <v-btn icon size="x-small" variant="text" color="error" :title="t('dev.unbind')" @click="unbind(binding)">
                        <v-icon size="16">mdi-link-variant-off</v-icon>
                      </v-btn>
                    </td>
                  </tr>
                  <tr v-if="selected.bindings.length === 0">
                    <td colspan="4" class="text-caption text-medium-emphasis">{{ t('dev.noParameterBindings') }}</td>
                  </tr>
                </tbody>
              </v-table>
              <v-alert v-if="confirmDelete" type="warning" density="compact" variant="tonal" class="mt-4">
                <div class="d-flex align-center">
                  <span>{{ t('dev.deleteParameterConfirm', { name: selected.name }) }}</span>
                  <v-spacer />
                  <v-btn size="small" variant="text" @click="confirmDelete = false">{{ t('dev.cancel') }}</v-btn>
                  <v-btn size="small" color="error" variant="flat" :loading="saving" @click="removeParameter">{{ t('dev.delete') }}</v-btn>
                </div>
              </v-alert>
            </template>
            <div v-else class="parameter-empty text-caption text-medium-emphasis">
              {{ t('dev.selectParameter') }}
            </div>
          </v-col>
        </v-row>
      </v-card-text>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { authoringApi } from '@/services/authoringApi';
import type { AuthoringParameterBinding, AuthoringParameterInfo, AuthoringPlanDocument } from '@/types/authoring';

const props = defineProps<{
  modelValue: boolean;
  sessionId: string;
  parameters: AuthoringParameterInfo[];
  scopeFilterStepId?: string | null;
  focusParameterName?: string | null;
  focusScopeStepId?: string | null;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  changed: [plan: AuthoringPlanDocument];
  locate: [binding: AuthoringParameterBinding];
}>();

const { t } = useI18n();
const search = ref('');
const selectedKey = ref('');
const valueDraft = ref('');
const error = ref('');
const saving = ref(false);
const confirmDelete = ref(false);

const filteredParameters = computed(() => {
  const term = search.value.trim().toLowerCase();
  return props.parameters
    .filter((parameter) => props.scopeFilterStepId == null || parameter.scopeStepId === props.scopeFilterStepId)
    .filter((parameter) => !term
      || parameter.name.toLowerCase().includes(term)
      || parameter.displayName.toLowerCase().includes(term)
      || parameter.bindings.some((binding) => binding.stepPath.toLowerCase().includes(term)));
});

const selected = computed(() => props.parameters.find((parameter) => keyOf(parameter) === selectedKey.value) ?? null);

watch(() => props.modelValue, (open) => {
  if (!open) return;
  error.value = '';
  confirmDelete.value = false;
  search.value = '';
  const focus = props.parameters.find((parameter) =>
    parameter.name === props.focusParameterName
    && (props.focusScopeStepId === undefined || parameter.scopeStepId === props.focusScopeStepId));
  const fallback = filteredParameters.value[0];
  if (focus) select(focus);
  else if (fallback) select(fallback);
  else {
    selectedKey.value = '';
    valueDraft.value = '';
  }
});

watch(filteredParameters, (parameters) => {
  if (selected.value) return;
  if (parameters[0]) select(parameters[0]);
});

function keyOf(parameter: AuthoringParameterInfo) {
  return `${parameter.scopeStepId ?? 'plan'}:${parameter.name}`;
}

function select(parameter: AuthoringParameterInfo) {
  selectedKey.value = keyOf(parameter);
  valueDraft.value = parameter.value ?? '';
  error.value = '';
  confirmDelete.value = false;
}

function close(value = false) {
  if (saving.value) return;
  emit('update:modelValue', value);
}

async function saveValue() {
  if (!selected.value || saving.value || !selected.value.writable) return;
  saving.value = true;
  error.value = '';
  try {
    const plan = await authoringApi.updateParameter(
      props.sessionId,
      selected.value.scopeStepId,
      selected.value.name,
      valueDraft.value
    );
    emit('changed', plan);
  } catch (ex) {
    error.value = ex instanceof Error ? ex.message : String(ex);
  } finally {
    saving.value = false;
  }
}

async function unbind(binding: AuthoringParameterBinding) {
  if (!selected.value || saving.value) return;
  saving.value = true;
  error.value = '';
  try {
    const plan = await authoringApi.unbindParameter(
      props.sessionId,
      selected.value.scopeStepId,
      selected.value.name,
      binding.stepId,
      binding.member
    );
    emit('changed', plan);
  } catch (ex) {
    error.value = ex instanceof Error ? ex.message : String(ex);
  } finally {
    saving.value = false;
  }
}

async function removeParameter() {
  if (!selected.value || saving.value) return;
  saving.value = true;
  error.value = '';
  try {
    const plan = await authoringApi.deleteParameter(
      props.sessionId,
      selected.value.scopeStepId,
      selected.value.name
    );
    confirmDelete.value = false;
    selectedKey.value = '';
    emit('changed', plan);
  } catch (ex) {
    error.value = ex instanceof Error ? ex.message : String(ex);
  } finally {
    saving.value = false;
  }
}
</script>

<style scoped>
.parameter-manager-body {
  min-height: 520px;
}
.parameter-list-column {
  border-right: 1px solid #dbe5f1;
}
.parameter-list {
  max-height: 470px;
  overflow-y: auto;
}
.parameter-bindings {
  border: 1px solid #dbe5f1;
}
.parameter-empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 320px;
}
</style>
