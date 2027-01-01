<template>
  <template v-if="node.kind === 'available' || node.kind === 'suggested'">
    <v-select
      :model-value="resourceUnresolved ? '' : node.value ?? ''"
      :items="node.options ?? []"
      item-title="displayName"
      item-value="value"
      :disabled="disabled || node.readOnly"
      variant="outlined"
      density="compact"
      hide-details
      clearable
      @update:model-value="(value: string | null) => emitValue(value)"
    >
      <template #item="{ props: itemProps, item }">
        <v-list-item
          v-bind="itemProps"
          @click="emitResourceOption(item.raw?.value ?? item.value)"
        />
      </template>
    </v-select>
  </template>

  <template v-else-if="node.kind === 'multi'">
    <v-select
      :model-value="selectedValues"
      :items="node.options ?? []"
      item-title="displayName"
      item-value="value"
      :disabled="disabled || node.readOnly"
      variant="outlined"
      density="compact"
      hide-details
      multiple
      chips
      @update:model-value="(values: string[] | null) => emitMulti(values ?? [])"
    />
  </template>

  <template v-else-if="node.kind === 'bool'">
    <v-switch
      :model-value="node.value === 'true' || node.value === 'True'"
      :disabled="disabled || node.readOnly"
      color="primary"
      hide-details
      density="compact"
      @update:model-value="(value: boolean | null) => emitValue(value ? 'true' : 'false')"
    />
  </template>

  <template v-else-if="node.kind === 'custom'">
    <component
      v-if="resolveAnnotationRenderer(node.customType)"
      :is="resolveAnnotationRenderer(node.customType)"
      :node="node"
      :disabled="disabled || node.readOnly"
      @update:annotation="(update: any) => emit('update:annotation', { ...update, member: memberName })"
    />
    <div v-else class="annotation-readonly">{{ node.value || node.customType || node.displayName }}</div>
  </template>

  <template v-else-if="node.kind === 'collection'">
    <CollectionField
      :node="node"
      :disabled="disabled || node.readOnly"
      @update:annotation="(update) => emit('update:annotation', { ...update, member: memberName })"
    />
  </template>

  <template v-else-if="node.kind === 'method'">
    <v-btn
      size="small"
      variant="tonal"
      :disabled="disabled || node.readOnly"
      @click="emit('update:annotation', { member: memberName, value: null, operation: 'invoke' })"
    >
      {{ node.displayName }}
    </v-btn>
  </template>

  <template v-else-if="node.kind === 'members' && node.members && !node.stringEditable">
    <div class="text-caption text-medium-emphasis">{{ node.value || node.displayName }}</div>
  </template>

  <ServerFilePathField
    v-else-if="node.kind === 'file' || node.kind === 'directory'"
    :node="node"
    :model-value="node.value"
    :member-name="memberName"
    :disabled="disabled || node.readOnly"
    @update:annotation="(update) => emit('update:annotation', update)"
  />

  <AnnotationTextField
    v-else
    :model-value="node.value"
    :member="memberName"
    :type="node.kind === 'number' ? 'number' : 'text'"
    :placeholder="node.example ?? undefined"
    :disabled="disabled || node.readOnly"
    :write-error="writeError"
    :write-pending="writePending"
    @update:annotation="(update) => emit('update:annotation', update)"
  />
</template>

<script setup lang="ts">
import { computed } from 'vue';
import CollectionField from '@/components/CollectionField.vue';
import ServerFilePathField from '@/components/ServerFilePathField.vue';
import AnnotationTextField from '@/components/AnnotationTextField.vue';
import { resolveAnnotationRenderer } from '@/components/annotationRegistry';
import type { AuthoringAnnotationNode, AuthoringAnnotationUpdate } from '@/types/authoring';

const props = defineProps<{
  node: AuthoringAnnotationNode;
  memberName: string;
  disabled?: boolean;
  writeError?: string;
  writePending?: boolean;
  resourceUnresolved?: boolean;
}>();
const emit = defineEmits<{
  'update:annotation': [update: AuthoringAnnotationUpdate];
  'resource-selected': [update: AuthoringAnnotationUpdate];
}>();

const selectedValues = computed(() =>
  (props.node.options ?? []).filter((option) => option.selected).map((option) => option.value));



function emitValue(value: string | null) {
  emit('update:annotation', {
    member: props.memberName,
    value,
    ...(props.node.resourceCandidates ? { userSelected: value != null } : {})
  });
}

function emitResourceOption(value: unknown) {
  if (!props.node.resourceCandidates || value == null) return;
  emit('resource-selected', { member: props.memberName, value: String(value), userSelected: true });
}

function emitMulti(values: string[]) {
  emit('update:annotation', { member: props.memberName, value: null, values: [...values] });
}
</script>
