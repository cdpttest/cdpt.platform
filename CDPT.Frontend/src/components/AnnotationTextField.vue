<template>
  <div class="annotation-text-row">
    <v-text-field
      v-model="draft"
      :type="type"
      :placeholder="placeholder"
      :disabled="disabled"
      :error="!!writeError"
      variant="outlined"
      density="compact"
      hide-details
      @focus="focused = true"
      @blur="focused = false; commit()"
      @change="commit"
      @keydown.enter="commit"
    />
  </div>
</template>

<script setup lang="ts">
import { ref, watch } from 'vue';

const props = withDefaults(defineProps<{
  modelValue: string | null;
  member: string;
  disabled?: boolean;
  type?: string;
  placeholder?: string;
  writeError?: string;
  writePending?: boolean;
}>(), {
  disabled: false,
  type: 'text',
  placeholder: undefined,
  writeError: '',
  writePending: false
});
const emit = defineEmits<{
  'update:annotation': [update: { member: string; value: string | null }];
}>();

const draft = ref(props.modelValue ?? '');
const focused = ref(false);
let confirmed = props.modelValue ?? '';
// The draft submitted by the latest commit. It is released when that write settles,
// so a failed value can be retried while a fast blur/change cannot send twice.
let pendingDraft: string | null = null;

watch(() => props.modelValue, (value) => {
  // A failed write leaves the node on its old value; do not replace the user's draft.
  confirmed = value ?? '';
  if (!focused.value && !props.writeError) draft.value = value ?? '';
});

watch(() => props.writeError, (error) => {
  if (!error && !focused.value) draft.value = props.modelValue ?? '';
});

watch(() => props.writePending, (pending, wasPending) => {
  if (wasPending && !pending) {
    const submitted = pendingDraft;
    pendingDraft = null;
    // A successful write may return a canonical value such as a normalized number.
    // Adopt it immediately so a later blur does not submit the same edit again.
    // A failed write keeps the draft so the operator can correct or retry it.
    // Do not overwrite text typed while the previous write was in flight. Only
    // adopt a canonical server value when this field still has no newer draft.
    if (!props.writeError && (!focused.value || draft.value === submitted)) {
      draft.value = props.modelValue ?? '';
    }
  }
});

function commit() {
  // blur and change can both fire for one edit; submit only once.
  // A successful canonical response changes confirmed; a failed draft remains retryable.
  if (draft.value === confirmed || draft.value === pendingDraft) return;
  pendingDraft = draft.value;
  emit('update:annotation', { member: props.member, value: draft.value });
}
</script>

<style scoped>
.annotation-text-row {
  display: flex;
  align-items: center;
  gap: 6px;
}
.annotation-text-row :deep(.v-input) {
  flex: 1 1 auto;
  min-width: 0;
}
</style>
