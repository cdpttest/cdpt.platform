<template>
  <div class="server-file-path-field">
    <div class="server-file-path-row">
      <v-text-field
        :model-value="modelValue ?? ''"
        :placeholder="t('dev.serverPathPlaceholder')"
        :prepend-inner-icon="node.isDirectoryPath ? 'mdi-folder-outline' : 'mdi-file-outline'"
        :append-inner-icon="'mdi-folder-open-outline'"
        :disabled="disabled || node.readOnly"
        variant="outlined"
        density="compact"
        hide-details
        @click:append-inner="pickerOpen = true"
        @change="onChanged"
      />
      <v-tooltip v-if="warning" location="top">
        <template #activator="{ props: tooltipProps }">
          <v-icon v-bind="tooltipProps" class="server-file-warning" color="warning" size="18">mdi-alert-circle-outline</v-icon>
        </template>
        {{ warning }}
      </v-tooltip>
    </div>

    <FilePickerDialog
      v-model="pickerOpen"
      :initial-path="modelValue ?? ''"
      :directory-only="node.isDirectoryPath === true"
      @select="onPicked"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import FilePickerDialog from '@/components/FilePickerDialog.vue';
import { authoringApi } from '@/services/authoringApi';
import type { AuthoringAnnotationNode, AuthoringFileValidation } from '@/types/authoring';

const props = defineProps<{
  node: AuthoringAnnotationNode;
  modelValue: string | null;
  memberName: string;
  disabled?: boolean;
}>();
const emit = defineEmits<{
  'update:annotation': [update: { member: string; value: string | null }];
}>();

const { t } = useI18n();
const pickerOpen = ref(false);
const validation = ref<AuthoringFileValidation | null>(null);

const warning = computed(() => {
  if (!props.modelValue?.trim() || !validation.value) return '';
  const result = validation.value;
  if (result.error) return result.error;
  if (!result.exists && !result.parentExists) return t('dev.serverPathMissing');
  if (!result.exists) return t('dev.serverPathNotCreated');
  if (props.node.isDirectoryPath && !result.isDirectory) return t('dev.serverDirectoryExpected');
  if (!props.node.isDirectoryPath && !result.isFile) return t('dev.serverFileExpected');
  return '';
});

watch(() => props.modelValue, (value) => { void validate(value); }, { immediate: true });

async function validate(value: string | null) {
  if (!value?.trim()) {
    validation.value = null;
    return;
  }
  try {
    validation.value = await authoringApi.validateFile(value);
  } catch {
    validation.value = null;
  }
}

function emitValue(value: string | null) {
  emit('update:annotation', { member: props.memberName, value });
  void validate(value);
}

function onChanged(value: string | Event | null) {
  // Vuetify's v-text-field change event can surface the native Event rather than the
  // string value. Normalize both forms so an Event object is never posted as `value`.
  const next = typeof value === 'string'
    ? value
    : value && typeof value === 'object' && 'target' in value
      ? (value.target as HTMLInputElement | null)?.value ?? null
      : null;
  emitValue(next);
}

function onPicked(path: string) {
  emitValue(path);
}
</script>

<style scoped>
.server-file-path-field {
  min-width: 0;
}
.server-file-path-row {
  display: flex;
  align-items: center;
  gap: 6px;
}
.server-file-path-row :deep(.v-input) {
  flex: 1 1 auto;
  min-width: 0;
}
.server-file-warning {
  flex: 0 0 auto;
  cursor: help;
}
</style>
