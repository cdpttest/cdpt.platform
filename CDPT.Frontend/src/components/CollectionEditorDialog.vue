<template>
  <v-dialog v-model="model" max-width="95vw" scrollable>
    <v-card class="collection-dialog-card" :style="{ width: `${dialogWidth}px`, height: `${dialogHeight}px` }">
      <v-card-title class="d-flex align-center">
        <span>{{ node.displayName }}</span>
        <v-chip v-if="node.collectionKind" size="x-small" variant="tonal" class="ml-2">{{ node.collectionKind }}</v-chip>
        <v-spacer />
        <v-btn icon variant="text" @click="model = false"><v-icon>mdi-close</v-icon></v-btn>
      </v-card-title>
      <v-card-text class="collection-dialog-body">
        <v-alert v-if="node.description" type="info" variant="tonal" density="compact" class="mb-2">{{ node.description }}</v-alert>

        <template v-if="node.collectionKind === 'resource'">
          <div class="resource-choice-list">
            <v-checkbox
              v-for="candidate in node.resourceCandidates ?? []"
              :key="candidate.id"
              v-model="selectedResources"
              :value="candidate.value"
              :label="candidate.displayName"
              density="compact"
              hide-details
            />
            <div v-if="!(node.resourceCandidates ?? []).length" class="text-medium-emphasis">{{ t('dev.noResourceCandidates') }}</div>
          </div>
          <div class="d-flex justify-end mt-2">
            <v-btn color="primary" size="small" variant="flat" :disabled="disabled" @click="saveResources">{{ t('dev.applyCollection') }}</v-btn>
          </div>
        </template>

        <template v-else>
          <v-table v-if="rows.length" density="compact" class="collection-table" :style="{ minWidth: `${tableMinWidth}px` }">
            <thead>
              <tr>
                <th v-for="column in columns" :key="column.name" :style="{ minWidth: cellMinWidth(column) }">{{ column.displayName }}</th>
                <th class="collection-actions">
                  <v-btn icon size="x-small" variant="text" color="primary" :disabled="disabled || node.canAdd === false" @click="addRow">
                    <v-icon size="16">mdi-plus</v-icon>
                  </v-btn>
                </th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(row, rowIndex) in rows" :key="rowIndex">
                <td
                  v-for="(cell, columnIndex) in row.cells"
                  :key="cell.name || columnIndex"
                  :class="{ 'collection-select-cell': cell.kind === 'available' || cell.kind === 'suggested' }"
                  :style="{ minWidth: cellMinWidth(cell) }"
                >
                  <div
                    v-if="cell.kind === 'available' || cell.kind === 'suggested'"
                    class="collection-select-wrap"
                  >
                    <select
                      class="collection-native-select"
                      :value="cell.value ?? ''"
                      :disabled="disabled || cell.readOnly"
                      @change="(event: Event) => updateCell(rowIndex, cell, (event.target as HTMLSelectElement).value)"
                    >
                      <option v-for="option in cell.options ?? []" :key="option.id" :value="option.value">
                        {{ option.displayName }}
                      </option>
                    </select>
                    <span class="collection-select-arrow">▾</span>
                  </div>
                  <v-checkbox
                    v-else-if="cell.kind === 'bool'"
                    :model-value="cell.value === 'true' || cell.value === 'True'"
                    density="compact"
                    hide-details
                    :disabled="disabled || cell.readOnly"
                    @update:model-value="(value: boolean | null) => updateCell(rowIndex, cell, value ? 'true' : 'false')"
                  />
                  <v-btn
                    v-else-if="cell.kind === 'members' || cell.kind === 'collection'"
                    size="x-small"
                    variant="tonal"
                    :disabled="disabled || cell.readOnly"
                    @click="openNested(rowIndex, cell)"
                  >
                    {{ t('dev.editNested') }}
                  </v-btn>
                  <v-text-field
                    v-else
                    :model-value="cell.value ?? ''"
                    :type="cell.kind === 'number' ? 'number' : 'text'"
                    density="compact"
                    variant="outlined"
                    hide-details
                    :disabled="disabled || cell.readOnly"
                    @change="(value: string | Event | null) => updateCell(rowIndex, cell, normalizeCellValue(value))"
                    @keydown.enter="(event: KeyboardEvent) => updateCell(rowIndex, cell, (event.target as HTMLInputElement).value)"
                  />
                </td>
                <td class="collection-actions">
                  <v-btn icon size="x-small" variant="text" color="primary" :disabled="disabled || node.canAdd === false" @click="insertRow(rowIndex)">
                    <v-icon size="16">mdi-plus</v-icon>
                  </v-btn>
                  <v-btn icon size="x-small" variant="text" color="error" :disabled="disabled || node.canRemove === false" @click="removeRow(rowIndex)">
                    <v-icon size="16">mdi-minus</v-icon>
                  </v-btn>
                </td>
              </tr>
            </tbody>
          </v-table>
          <div v-else class="collection-empty">
            <span>{{ t('dev.noRows') }}</span>
            <v-btn size="small" variant="tonal" color="primary" :disabled="disabled || node.canAdd === false" @click="addRow">{{ t('dev.addRow') }}</v-btn>
          </div>
        </template>
      </v-card-text>
      <div class="collection-dialog-resizer" title="Resize" @pointerdown="startResize" />
    </v-card>
  </v-dialog>

  <v-dialog v-model="nestedOpen" max-width="920" scrollable>
    <v-card>
      <v-card-title>{{ nestedTitle }}</v-card-title>
      <v-card-text>
        <AnnotationEditor
          v-if="nestedNode?.members"
          :annotations="nestedNode.members"
          :disabled="disabled"
          @update:annotation="onNestedUpdate"
        />
        <div v-else class="text-medium-emphasis">{{ t('dev.noNestedAnnotations') }}</div>
      </v-card-text>
      <v-card-actions><v-spacer /><v-btn variant="text" @click="nestedOpen = false">{{ t('dev.close') }}</v-btn></v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, defineAsyncComponent, onBeforeUnmount, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import type { AuthoringAnnotationNode } from '@/types/authoring';

// Break the recursive AnnotationEditor → CollectionField → dialog → editor cycle.
const AnnotationEditor = defineAsyncComponent(() => import('@/components/AnnotationEditor.vue'));

type AnnotationUpdate = {
  member: string;
  value: string | null;
  isEnabled?: boolean | null;
  operation?: string | null;
  index?: number | null;
  column?: string | null;
  menuIndex?: number | null;
  nestedMember?: string | null;
};

const props = withDefaults(defineProps<{
  modelValue: boolean;
  node: AuthoringAnnotationNode;
  disabled?: boolean;
}>(), {
  disabled: false
});
const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  'update:annotation': [update: AnnotationUpdate];
}>();

const { t } = useI18n();
const model = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit('update:modelValue', value)
});
const selectedResources = ref<string[]>([]);
const nestedOpen = ref(false);
const nestedNode = ref<AuthoringAnnotationNode | null>(null);
const nestedTitle = ref('');
const nestedTarget = ref<{ rowIndex: number; column: string } | null>(null);
const dialogWidth = ref(1180);
const dialogHeight = ref(620);
let resizeOrigin = { x: 0, y: 0, width: 0, height: 0 };

const rows = computed(() => props.node.collectionRows ?? []);
const columns = computed(() => {
  const longest = rows.value.reduce((best, row) => row.cells.length > best.length ? row.cells : best, [] as AuthoringAnnotationNode[]);
  return longest.length ? longest : [{ name: 'value', displayName: 'Value' } as AuthoringAnnotationNode];
});

const tableMinWidth = computed(() =>
  columns.value.reduce((width, column) => width + cellMinWidthPx(column), 76));

function cellMinWidthPx(_cell: AuthoringAnnotationNode): number {
  return 6 * 8 + 20;
}

function cellMinWidth(_cell: AuthoringAnnotationNode): string {
  return 'calc(6ch + 20px)';
}

function startResize(event: PointerEvent) {
  if (event.button !== 0) return;
  resizeOrigin = { x: event.clientX, y: event.clientY, width: dialogWidth.value, height: dialogHeight.value };
  window.addEventListener('pointermove', onResizeMove);
  window.addEventListener('pointerup', stopResize, { once: true });
  event.preventDefault();
}

function onResizeMove(event: PointerEvent) {
  dialogWidth.value = Math.max(640, Math.min(window.innerWidth - 32, resizeOrigin.width + event.clientX - resizeOrigin.x));
  dialogHeight.value = Math.max(320, Math.min(window.innerHeight - 64, resizeOrigin.height + event.clientY - resizeOrigin.y));
}

function stopResize() {
  window.removeEventListener('pointermove', onResizeMove);
}

function normalizeCellValue(value: string | Event | null): string | null {
  if (typeof value === 'string' || value === null) return value;
  return (value.target as HTMLInputElement | null)?.value ?? null;
}

onBeforeUnmount(stopResize);

watch(() => props.node.resourceCandidates, (candidates) => {
  selectedResources.value = (candidates ?? []).filter((candidate) => candidate.selected).map((candidate) => candidate.value);
}, { immediate: true });

function addRow() {
  emit('update:annotation', { member: props.node.name, value: null, operation: 'add' });
}

function insertRow(index: number) {
  emit('update:annotation', { member: props.node.name, value: null, operation: 'insert', index });
}

function removeRow(index: number) {
  emit('update:annotation', { member: props.node.name, value: null, operation: 'remove', index });
}

function updateCell(index: number, cell: AuthoringAnnotationNode, value: string | null) {
  emit('update:annotation', {
    member: props.node.name,
    value,
    operation: 'setcell',
    index,
    column: cell.name
  });
}

function openNested(index: number, cell: AuthoringAnnotationNode) {
  nestedTarget.value = { rowIndex: index, column: cell.name };
  nestedNode.value = cell;
  nestedTitle.value = `${props.node.displayName} / ${cell.displayName}`;
  nestedOpen.value = true;
}

function onNestedUpdate(update: AnnotationUpdate) {
  const target = nestedTarget.value;
  if (!target) return;
  emit('update:annotation', {
    member: props.node.name,
    value: update.value,
    operation: 'setnested',
    index: target.rowIndex,
    column: target.column,
    nestedMember: update.member
  });
}

function saveResources() {
  emit('update:annotation', {
    member: props.node.name,
    value: JSON.stringify(selectedResources.value),
    operation: 'setresources'
  });
  model.value = false;
}
</script>

<style scoped>
.collection-dialog-card {
  position: relative;
  display: flex;
  flex-direction: column;
  max-width: 95vw;
  max-height: 90vh;
}

.collection-dialog-body {
  flex: 1 1 auto;
  min-height: 0;
  overflow: auto;
}

.collection-dialog-resizer {
  position: absolute;
  right: 2px;
  bottom: 2px;
  width: 18px;
  height: 18px;
  cursor: nwse-resize;
  background: linear-gradient(135deg, transparent 0 45%, #94a3b8 46% 52%, transparent 53% 62%, #94a3b8 63% 69%, transparent 70%);
}

.collection-table {
  width: 100%;
  border: 1px solid #d6e0ec;
}

.collection-table :deep(table) {
  width: 100%;
  table-layout: auto;
}

.collection-table :deep(.v-table__wrapper) {
  overflow-x: auto;
}

.collection-select-cell {
  min-width: 108px;
}

.collection-actions {
  width: 76px;
  min-width: 76px;
  text-align: right;
  white-space: nowrap;
}

.collection-select-wrap {
  position: relative;
  width: 100%;
}

.collection-native-select {
  display: block;
  width: 100%;
  min-width: 96px;
  height: 40px;
  padding: 0 24px 0 6px;
  appearance: none;
  border: 1px solid #94a3b8;
  border-radius: 4px;
  background: #fff;
  color: #0f172a;
  font-size: 13px;
}

.collection-select-arrow {
  position: absolute;
  top: 50%;
  right: 7px;
  transform: translateY(-52%);
  color: #475569;
  font-size: 12px;
  pointer-events: none;
}

.collection-empty {
  display: flex;
  align-items: center;
  gap: 12px;
  color: #64748b;
}

.resource-choice-list {
  max-height: 360px;
  overflow: auto;
  border: 1px solid #d6e0ec;
  padding: 4px 8px;
}
</style>
