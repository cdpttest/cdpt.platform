<template>
  <div class="collection-field">
    <template v-if="node.collectionKind === 'resource'">
      <v-select
        :model-value="selectedResources"
        :items="node.resourceCandidates ?? []"
        item-title="displayName"
        item-value="value"
        multiple
        chips
        closable-chips
        density="compact"
        variant="outlined"
        hide-details
        :disabled="disabled || node.readOnly"
        :placeholder="t('dev.selectResources')"
        class="resource-list-select"
        @update:model-value="onResourceSelection"
      />
    </template>
    <template v-else>
      <div class="d-flex align-center gap-2">
        <span class="collection-summary">{{ summary }}</span>
        <v-spacer />
        <v-btn
          size="x-small"
          variant="tonal"
          color="primary"
          prepend-icon="mdi-table-edit"
          :disabled="disabled || node.readOnly"
          @click="dialogOpen = true"
        >
          {{ t('dev.editCollection') }}
        </v-btn>
      </div>
      <CollectionEditorDialog
        v-model="dialogOpen"
        :node="node"
        :disabled="disabled || node.readOnly"
        @update:annotation="(update) => emit('update:annotation', update)"
      />
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import CollectionEditorDialog from '@/components/CollectionEditorDialog.vue';
import type { AuthoringAnnotationNode } from '@/types/authoring';

const props = defineProps<{
  node: AuthoringAnnotationNode;
  disabled?: boolean;
}>();
const emit = defineEmits<{
  'update:annotation': [update: {
    member: string;
    value: string | null;
    operation?: string | null;
    index?: number | null;
    column?: string | null;
    nestedMember?: string | null;
  }];
}>();

const { t } = useI18n();
const dialogOpen = ref(false);
const selectedResources = ref<string[]>([]);

watch(() => props.node.resourceCandidates, (candidates) => {
  selectedResources.value = (candidates ?? [])
    .filter((candidate) => candidate.selected)
    .map((candidate) => candidate.value);
}, { immediate: true });

const summary = computed(() => `${(props.node.collectionRows ?? []).length} item(s)`);

function onResourceSelection(value: string[] | null) {
  emit('update:annotation', {
    member: props.node.name,
    value: JSON.stringify(value ?? []),
    operation: 'setresources'
  });
}
</script>

<style scoped>
.collection-field {
  min-height: 32px;
}
.collection-summary {
  color: #64748b;
  font-size: 12px;
}
</style>
