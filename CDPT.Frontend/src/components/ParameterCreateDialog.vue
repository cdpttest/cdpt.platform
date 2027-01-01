<template>
  <v-dialog :model-value="modelValue" max-width="560" persistent @update:model-value="close">
    <v-card>
      <v-card-title class="d-flex align-center">
        {{ t('dev.parameterize') }}
        <v-spacer />
        <v-btn icon variant="text" size="small" :disabled="busy" @click="close(false)">
          <v-icon>mdi-close</v-icon>
        </v-btn>
      </v-card-title>
      <v-card-text>
        <div class="text-caption text-medium-emphasis mb-3">
          {{ t('dev.parameterizeSource', { step: request.stepPath, member: request.memberDisplayName }) }}
        </div>
        <v-select
          v-model="scopeStepId"
          :items="scopeOptions"
          item-title="title"
          item-value="value"
          :label="t('dev.parameterScope')"
          density="compact"
          variant="outlined"
          hide-details
          class="mb-3"
        />
        <v-text-field
          v-model="name"
          :label="t('dev.parameterName')"
          :placeholder="request.suggestedName"
          :hint="t('dev.parameterNameHint')"
          persistent-hint
          density="compact"
          variant="outlined"
          autofocus
          @keydown.enter.prevent="create"
        />
        <v-alert v-if="error" type="error" density="compact" variant="tonal" class="mt-3">{{ error }}</v-alert>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" :disabled="busy" @click="close(false)">{{ t('dev.cancel') }}</v-btn>
        <v-btn color="primary" variant="flat" :loading="busy" @click="create">{{ t('dev.parameterize') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { authoringApi } from '@/services/authoringApi';
import type { AuthoringPlanDocument } from '@/types/authoring';

const props = defineProps<{
  modelValue: boolean;
  sessionId: string;
  request: {
    stepId: string;
    stepPath: string;
    member: string;
    memberDisplayName: string;
    suggestedName: string;
    defaultScopeStepId: string | null;
  };
  scopeOptions: { title: string; value: string | null }[];
}>();

const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  changed: [plan: AuthoringPlanDocument];
}>();

const { t } = useI18n();
const busy = ref(false);
const error = ref('');
const name = ref('');
const scopeStepId = ref<string | null>(null);

watch(() => props.modelValue, (open) => {
  if (!open) return;
  name.value = props.request.suggestedName;
  scopeStepId.value = props.request.defaultScopeStepId;
  error.value = '';
}, { immediate: true });

function close(value = false) {
  if (busy.value) return;
  emit('update:modelValue', value);
}

async function create() {
  if (busy.value) return;
  busy.value = true;
  error.value = '';
  try {
    const plan = await authoringApi.createParameter(
      props.sessionId,
      props.request.stepId,
      props.request.member,
      scopeStepId.value,
      name.value.trim() || null
    );
    emit('changed', plan);
    emit('update:modelValue', false);
  } catch (ex) {
    error.value = ex instanceof Error ? ex.message : String(ex);
  } finally {
    busy.value = false;
  }
}
</script>
