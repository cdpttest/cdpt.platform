<template>
  <v-dialog v-model="model" max-width="980" scrollable>
    <v-card>
      <v-card-title class="d-flex align-center">
        <span>{{ t('dev.multiEditTitle') }}</span>
        <v-spacer />
        <v-btn icon variant="text" @click="model = false"><v-icon>mdi-close</v-icon></v-btn>
      </v-card-title>
      <v-card-subtitle>{{ t('dev.multiEditHint') }}</v-card-subtitle>
      <v-card-text>
        <div class="multi-step-list mb-3">
          <v-checkbox
            v-for="step in steps"
            :key="step.stepId"
            v-model="selectedIds"
            :value="step.stepId"
            :label="step.path"
            density="compact"
            hide-details
          />
        </div>
        <v-alert v-if="error" type="error" variant="tonal" class="mb-2">{{ error }}</v-alert>
        <AnnotationEditor
          v-if="annotations.length"
          :annotations="annotations"
          :disabled="busy"
          multi-object
          @update:annotation="onUpdate"
        />
        <div v-else class="text-medium-emphasis">{{ t('dev.multiEditSelectHint') }}</div>
      </v-card-text>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import AnnotationEditor from '@/components/AnnotationEditor.vue';
import { authoringApi } from '@/services/authoringApi';
import type { AuthoringAnnotationNode, AuthoringAnnotationUpdate, AuthoringPlanDocument, AuthoringStepNode } from '@/types/authoring';

const props = defineProps<{
  modelValue: boolean;
  sessionId: string;
  steps: AuthoringStepNode[];
}>();
const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  updated: [plan: AuthoringPlanDocument];
}>();

const { t } = useI18n();
const model = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit('update:modelValue', value)
});
const selectedIds = ref<string[]>([]);
const annotations = ref<AuthoringAnnotationNode[]>([]);
const busy = ref(false);
const error = ref('');

watch(() => props.modelValue, (opened) => {
  if (opened && selectedIds.value.length === 0) selectedIds.value = props.steps.slice(0, 2).map((step) => step.stepId);
  if (opened) void load();
});
watch(selectedIds, () => { if (props.modelValue) void load(); });

async function load() {
  if (!props.sessionId || selectedIds.value.length < 2) {
    annotations.value = [];
    return;
  }
  busy.value = true;
  error.value = '';
  try {
    annotations.value = await authoringApi.getMultiAnnotations(props.sessionId, selectedIds.value);
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : String(reason);
  } finally {
    busy.value = false;
  }
}

async function onUpdate(update: AuthoringAnnotationUpdate) {
  if (!props.sessionId || selectedIds.value.length < 2) return;
  busy.value = true;
  error.value = '';
  try {
    const plan = await authoringApi.setMultiAnnotation(props.sessionId, selectedIds.value, update.member, update.value, update.values);
    emit('updated', plan);
    await load();
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : String(reason);
  } finally {
    busy.value = false;
  }
}
</script>

<style scoped>
.multi-step-list {
  max-height: 160px;
  overflow: auto;
  border: 1px solid #d6e0ec;
  border-radius: 4px;
  padding: 4px 8px;
}
</style>
