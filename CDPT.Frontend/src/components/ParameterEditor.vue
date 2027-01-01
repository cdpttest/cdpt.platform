<template>
  <v-expansion-panels v-model="openGroups" multiple variant="accordion" class="parameter-groups">
    <v-expansion-panel v-for="group in groups" :key="group.name" :value="group.name">
      <v-expansion-panel-title class="group-title">{{ group.name }}</v-expansion-panel-title>
      <v-expansion-panel-text>
        <v-row dense>
          <v-col v-for="parameter in group.parameters" :key="parameter.name" cols="12" :md="parameter.typeName === 'resource-list' ? 12 : 6">
            <div v-if="parameter.typeName === 'break-condition'" class="special-parameter-field mb-3">
              <v-checkbox
                :model-value="breakOverride(parameter)"
                :label="label(parameter)"
                :disabled="parameter.readOnly"
                density="compact"
                hide-details
                color="primary"
                class="mb-1"
                @update:model-value="(checked: boolean | null) => setBreakOverride(parameter, !!checked)"
              />
              <v-select
                v-if="breakOverride(parameter)"
                :model-value="modelValue[parameter.name] ?? 'BreakOnError'"
                :items="breakOptions(parameter)"
                :disabled="parameter.readOnly"
                variant="outlined"
                density="compact"
                hide-details
                class="ml-8"
                @update:model-value="(value: string | null) => emit('update:parameter', parameter.name, value ?? 'BreakOnError')"
              />
              <div v-if="parameter.description" class="text-caption text-medium-emphasis mt-1">{{ parameter.description }}</div>
            </div>
            <div v-else-if="parameter.typeName === 'enabled'" class="special-parameter-field mb-3">
              <v-checkbox
                :model-value="enabledState(parameter).enabled"
                :label="t('dev.enableParameter')"
                :disabled="parameter.readOnly"
                density="compact"
                hide-details
                color="primary"
                class="mb-1"
                @update:model-value="(checked: boolean | null) => setEnabledState(parameter, !!checked, enabledState(parameter).value)"
              />
              <v-select
                v-if="parameter.options?.length"
                :model-value="enabledState(parameter).value"
                :items="parameter.options"
                :label="label(parameter)"
                :disabled="parameter.readOnly || !enabledState(parameter).enabled"
                variant="outlined"
                density="compact"
                hide-details
                @update:model-value="(value: string | null) => setEnabledState(parameter, enabledState(parameter).enabled, value ?? '')"
              />
              <v-checkbox
                v-else-if="parameter.valueTypeName === 'bool'"
                :model-value="enabledState(parameter).value === 'true'"
                :label="label(parameter)"
                :disabled="parameter.readOnly || !enabledState(parameter).enabled"
                density="compact"
                hide-details
                @update:model-value="(checked: boolean | null) => setEnabledState(parameter, enabledState(parameter).enabled, checked ? 'true' : 'false')"
              />
              <v-text-field
                v-else
                :model-value="enabledState(parameter).value"
                :label="label(parameter)"
                :disabled="parameter.readOnly || !enabledState(parameter).enabled"
                :type="isNumericType(parameter.valueTypeName) ? 'number' : 'text'"
                variant="outlined"
                density="compact"
                hide-details
                @update:model-value="(value: string | null) => setEnabledState(parameter, enabledState(parameter).enabled, value ?? '')"
              />
              <div v-if="parameter.description" class="text-caption text-medium-emphasis mt-1">{{ parameter.description }}</div>
            </div>
            <div v-else-if="parameter.typeName === 'object-list'" class="object-list-field mb-3">
              <div class="d-flex align-center ga-2">
                <div class="text-caption font-weight-bold">{{ label(parameter) }}</div>
                <v-btn size="x-small" variant="tonal" prepend-icon="mdi-table-edit" :disabled="parameter.readOnly" @click="openObjectList(parameter)">
                  {{ t('dev.editObjectList') }}
                </v-btn>
                <span class="text-caption text-medium-emphasis">{{ objectListCount(parameter) }} {{ t('dev.rows') }}</span>
              </div>
              <div v-if="parameter.description" class="text-caption text-medium-emphasis mt-1">{{ parameter.description }}</div>
            </div>
            <v-select
              v-else-if="parameter.typeName === 'resource-list'"
              :model-value="selectedResources(parameter)"
              :items="resourceCandidates(parameter)"
              :label="label(parameter)"
              :hint="parameter.description ?? undefined"
              :disabled="parameter.readOnly"
              variant="outlined"
              density="compact"
              multiple
              chips
              closable-chips
              hide-details
              class="mb-3"
              @update:model-value="(value: string[] | null) => emit('update:parameter', parameter.name, JSON.stringify(value ?? []))"
            >
              <template #item="{ props: itemProps, item }">
                <v-list-item v-bind="itemProps" :title="item.title" @click="emit('resource-selected', parameter.name)" />
              </template>
            </v-select>
            <v-select
              v-else-if="parameter.typeName === 'resource'"
              :model-value="modelValue[parameter.name] ?? ''"
              :items="resourceItems(parameter)"
              :label="label(parameter)"
              :hint="parameter.description ?? undefined"
              :disabled="parameter.readOnly"
              variant="outlined"
              density="compact"
              clearable
              hide-details
              class="mb-3"
              @update:model-value="(value: string | null) => emit('update:parameter', parameter.name, value ?? '')"
            >
              <template #item="{ props: itemProps, item }">
                <v-list-item v-bind="itemProps" :title="item.title" @click="emit('resource-selected', parameter.name)" />
              </template>
            </v-select>
            <v-switch
              v-else-if="parameter.typeName === 'bool'"
              :model-value="modelValue[parameter.name] === 'true'"
              :label="label(parameter)"
              :hint="parameter.description ?? undefined"
              :disabled="parameter.readOnly"
              color="primary"
              hide-details
              density="compact"
              class="mb-3"
              @update:model-value="(value: boolean | null) => emit('update:parameter', parameter.name, value ? 'true' : 'false')"
            />
            <v-select
              v-else-if="parameter.options?.length"
              :model-value="modelValue[parameter.name] ?? ''"
              :items="parameter.options"
              :label="label(parameter)"
              :hint="parameter.description ?? undefined"
              :disabled="parameter.readOnly"
              variant="outlined"
              density="compact"
              hide-details
              class="mb-3"
              @update:model-value="(value: string | null) => emit('update:parameter', parameter.name, value ?? '')"
            />
            <v-text-field
              v-else
              :model-value="modelValue[parameter.name] ?? ''"
              :label="label(parameter)"
              :hint="parameter.description ?? undefined"
              :type="parameter.typeName === 'string' || parameter.typeName === 'TimeSpan' ? 'text' : 'number'"
              :disabled="parameter.readOnly"
              variant="outlined"
              density="compact"
              hide-details
              class="mb-3"
              @update:model-value="(value: string | null) => emit('update:parameter', parameter.name, value ?? '')"
            />
          </v-col>
        </v-row>
      </v-expansion-panel-text>
    </v-expansion-panel>
    <v-expansion-panel v-if="groups.length === 0" value="empty">
      <v-expansion-panel-title>No editable parameters</v-expansion-panel-title>
      <v-expansion-panel-text>This object exposes no scalar or resource parameters.</v-expansion-panel-text>
    </v-expansion-panel>
  </v-expansion-panels>

  <v-dialog v-model="objectListOpen" max-width="1100" scrollable>
    <v-card>
      <v-card-title>{{ objectListParameter?.displayName }}</v-card-title>
      <v-card-text>
        <v-table density="compact" class="object-list-table">
          <thead>
            <tr>
              <th v-for="column in objectListColumns" :key="column.name">{{ column.displayName }}</th>
              <th class="object-list-actions">
                <v-btn icon size="x-small" variant="text" color="primary" :title="t('dev.addRow')" @click="addObjectRow(-1)">
                  <v-icon size="16">mdi-plus</v-icon>
                </v-btn>
              </th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="(row, index) in objectListRows" :key="index">
              <td v-for="column in objectListColumns" :key="column.name">
                <v-select
                  v-if="column.options.length"
                  v-model="row[column.name]"
                  :items="column.options"
                  density="compact"
                  variant="outlined"
                  hide-details
                  :disabled="column.readOnly"
                />
                <v-checkbox
                  v-else-if="column.typeName === 'bool'"
                  :model-value="row[column.name] === 'true'"
                  density="compact"
                  hide-details
                  :disabled="column.readOnly"
                  @update:model-value="(checked: boolean | null) => row[column.name] = checked ? 'true' : 'false'"
                />
                <v-text-field
                  v-else
                  v-model="row[column.name]"
                  density="compact"
                  variant="outlined"
                  hide-details
                  :type="isNumericColumn(column) ? 'number' : 'text'"
                  :disabled="column.readOnly"
                />
              </td>
              <td class="object-list-actions">
                <v-btn icon size="x-small" variant="text" color="primary" :title="t('dev.addRowBelow')" @click="addObjectRow(index)">
                  <v-icon size="16">mdi-plus</v-icon>
                </v-btn>
                <v-btn icon size="x-small" variant="text" color="error" :title="t('dev.deleteRow')" @click="removeObjectRow(index)">
                  <v-icon size="16">mdi-minus</v-icon>
                </v-btn>
              </td>
            </tr>
            <tr v-if="objectListRows.length === 0">
              <td :colspan="objectListColumns.length + 1" class="text-medium-emphasis">{{ t('dev.noRows') }}</td>
            </tr>
          </tbody>
        </v-table>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" @click="objectListOpen = false">{{ t('dev.cancel') }}</v-btn>
        <v-btn color="primary" variant="flat" @click="saveObjectList">{{ t('dev.applyTable') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';

const { t } = useI18n();

export interface EditableParameter {
  name: string;
  displayName: string;
  typeName: string;
  value: string;
  group: string | null;
  description: string | null;
  readOnly: boolean;
  options: string[];
  resourceTypeName?: string | null;
  resourceCandidates?: string[] | null;
  columns?: EditableColumn[] | null;
  valueTypeName?: string | null;
}

export interface EditableColumn {
  name: string;
  displayName: string;
  typeName: string;
  options: string[];
  readOnly: boolean;
}

const props = defineProps<{
  parameters: EditableParameter[];
  modelValue: Record<string, string>;
}>();

const emit = defineEmits<{
  'update:parameter': [name: string, value: string];
  'resource-selected': [name: string];
}>();

const objectListOpen = ref(false);
const objectListParameter = ref<EditableParameter | null>(null);
const objectListRows = ref<Record<string, string>[]>([]);
const objectListColumns = computed(() => objectListParameter.value?.columns ?? []);

const groups = computed(() => {
  const map = new Map<string, EditableParameter[]>();
  for (const parameter of props.parameters) {
    const key = parameter.group?.trim() || 'General';
    if (!map.has(key)) map.set(key, []);
    map.get(key)!.push(parameter);
  }
  return [...map.entries()].map(([name, parameters]) => ({ name, parameters }));
});

const openGroups = ref<string[]>([]);
watch(groups, (value) => {
  const names = value.map((group) => group.name);
  const next = [...openGroups.value];
  for (const name of names) {
    if (!next.includes(name)) next.push(name);
  }
  openGroups.value = next;
}, { immediate: true });

function resourceItems(parameter: EditableParameter) {
  return (parameter.resourceCandidates ?? []).map((name) => ({ title: name, value: name }));
}

function resourceCandidates(parameter: EditableParameter) {
  return parameter.resourceCandidates ?? [];
}

function selectedResources(parameter: EditableParameter) {
  const raw = props.modelValue[parameter.name] ?? '[]';
  try {
    const parsed = JSON.parse(raw) as unknown;
    return Array.isArray(parsed) ? parsed.map(String) : [];
  } catch {
    return raw.split(',').map((item) => item.trim()).filter(Boolean);
  }
}

function breakOptions(parameter: EditableParameter) {
  return (parameter.options ?? []).filter((option) => option !== 'Inherit');
}

function breakOverride(parameter: EditableParameter) {
  const value = props.modelValue[parameter.name] ?? 'Inherit';
  return value !== '' && value !== 'Inherit';
}

function setBreakOverride(parameter: EditableParameter, checked: boolean) {
  emit('update:parameter', parameter.name, checked ? (breakOptions(parameter)[0] ?? 'Inherit') : 'Inherit');
}

interface EnabledState {
  enabled: boolean;
  value: string;
}

function enabledState(parameter: EditableParameter): EnabledState {
  const raw = props.modelValue[parameter.name] ?? '{"enabled":false,"value":""}';
  try {
    const parsed = JSON.parse(raw) as Partial<EnabledState>;
    return {
      enabled: parsed.enabled === true,
      value: parsed.value == null ? '' : String(parsed.value)
    };
  } catch {
    return { enabled: true, value: raw };
  }
}

function setEnabledState(parameter: EditableParameter, enabled: boolean, value: string) {
  emit('update:parameter', parameter.name, JSON.stringify({ enabled, value }));
}

function isNumericType(typeName: string | null | undefined) {
  return !!typeName && ['byte', 'sbyte', 'short', 'ushort', 'int', 'uint', 'long', 'ulong', 'float', 'double', 'decimal'].includes(typeName);
}

function objectRows(parameter: EditableParameter) {
  try {
    const parsed = JSON.parse(props.modelValue[parameter.name] ?? '[]') as unknown;
    return Array.isArray(parsed) ? parsed.filter((item): item is Record<string, string> => !!item && typeof item === 'object') : [];
  } catch {
    return [];
  }
}

function objectListCount(parameter: EditableParameter) {
  return objectRows(parameter).length;
}

function emptyObjectRow() {
  return Object.fromEntries(objectListColumns.value.map((column) => [
    column.name,
    column.typeName === 'bool' ? 'false' : (column.options[0] ?? '')
  ]));
}

function openObjectList(parameter: EditableParameter) {
  objectListParameter.value = parameter;
  objectListRows.value = objectRows(parameter).map((row) => {
    const next: Record<string, string> = {};
    for (const column of objectListColumns.value) next[column.name] = row[column.name] ?? '';
    return next;
  });
  objectListOpen.value = true;
}

function addObjectRow(index: number) {
  const row = emptyObjectRow();
  if (index < 0) objectListRows.value.push(row);
  else objectListRows.value.splice(index + 1, 0, row);
}

function removeObjectRow(index: number) {
  objectListRows.value.splice(index, 1);
}

function saveObjectList() {
  if (!objectListParameter.value) return;
  emit('update:parameter', objectListParameter.value.name, JSON.stringify(objectListRows.value));
  objectListOpen.value = false;
}

function isNumericColumn(column: EditableColumn) {
  return isNumericType(column.typeName);
}

function label(parameter: EditableParameter) {
  return parameter.displayName;
}
</script>

<style scoped>
.parameter-groups {
  --v-expansion-panel-title-min-height: 34px;
}

.group-title {
  font-size: 12px;
  font-weight: 700;
  color: #35547f;
  text-transform: uppercase;
  letter-spacing: 0.03em;
  min-height: 34px;
}

.special-parameter-field,
.object-list-field {
  border: 1px solid #d7e0ee;
  border-radius: 6px;
  padding: 8px 10px;
  background: #f8fbff;
}

.object-list-table {
  border: 1px solid #d7e0ee;
}

.object-list-table :deep(th),
.object-list-table :deep(td) {
  padding: 4px 6px;
  vertical-align: middle;
}

.object-list-table :deep(.v-field) {
  min-width: 120px;
}

.object-list-actions {
  width: 84px;
  white-space: nowrap;
}


</style>
