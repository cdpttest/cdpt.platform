<template>
  <div class="input-reference-editor">
    <div class="d-flex align-center flex-wrap ga-2">
      <v-chip v-if="node.inputSourceStepPath" size="small" variant="tonal" color="indigo" prepend-icon="mdi-link-variant">
        {{ node.inputSourceStepPath }} / {{ node.inputSourceDisplayName || node.inputSourceMember }}
      </v-chip>
      <v-chip v-else size="small" variant="tonal">{{ t('dev.inputNotBound') }}</v-chip>
      <v-btn
        v-if="!node.inputSourceStepId"
        size="x-small"
        variant="tonal"
        color="indigo"
        :disabled="disabled || !node.inputOutputCanAssign"
        @click="emit('action', 'bind-input-reference')"
      >
        {{ t('dev.bindOutput') }}
      </v-btn>
      <v-btn
        v-if="node.inputOutputCanUnassign"
        size="x-small"
        variant="text"
        color="error"
        :disabled="disabled"
        @click="emit('action', 'unbind-input-reference')"
      >
        {{ t('dev.unbindOutput') }}
      </v-btn>
    </div>
    <div v-if="node.inputOutputReason" class="text-caption text-warning mt-1">{{ node.inputOutputReason }}</div>
    <div class="text-caption text-medium-emphasis mt-1">{{ t('dev.inputReferenceHint') }}</div>
  </div>
</template>

<script setup lang="ts">
import { useI18n } from 'vue-i18n';
import type { AuthoringAnnotationNode } from '@/types/authoring';

defineProps<{
  node: AuthoringAnnotationNode;
  disabled?: boolean;
}>();

const emit = defineEmits<{
  action: [action: 'bind-input-reference' | 'unbind-input-reference'];
}>();

const { t } = useI18n();
</script>

<style scoped>
.input-reference-editor {
  padding: 4px 0;
}
</style>
