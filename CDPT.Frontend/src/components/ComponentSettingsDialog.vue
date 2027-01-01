<template>
  <v-dialog v-model="model" max-width="1080" scrollable :persistent="loading || saving">
    <v-card data-testid="component-settings-dialog">
      <v-card-title>
        <span>{{ draft?.displayName || t('dev.componentSettings') }}</span>
        <v-spacer />
        <span v-if="draft?.filePath" class="text-caption">{{ t('dev.componentFilePath') }}: {{ draft.filePath }}</span>
      </v-card-title>
      <v-card-text>
        <div v-if="loading" class="d-flex justify-center pa-8">
          <v-progress-circular indeterminate color="primary" />
        </div>
        <template v-else-if="draft">
          <v-alert v-if="draft.diagnostics?.length" type="warning" variant="tonal" class="mb-2">
            <div class="font-weight-bold mb-1">{{ t('dev.xmlDllMismatch') }}</div>
            <div v-for="message in draft.diagnostics" :key="message">{{ message }}</div>
          </v-alert>
          <div v-if="draft.isList" class="component-list-layout">
            <div class="component-list-pane">
              <div class="resource-heading">
                <span>{{ t('dev.items') }}</span>
                <v-btn
                  size="x-small"
                  variant="text"
                  prepend-icon="mdi-plus"
                  data-testid="component-add-item"
                  :disabled="saving"
                  @click="addItemDialog = true"
                >{{ t('dev.add') }}</v-btn>
              </div>
              <v-list density="compact" nav class="component-items">
                <v-list-item
                  v-for="item in draft.items"
                  :key="item.name"
                  :active="selectedItem === item"
                  :data-testid="`component-item-${item.name}`"
                  @click="selectedItem = item"
                >
                  <v-list-item-title>{{ item.name }}</v-list-item-title>
                  <v-list-item-subtitle>{{ item.typeName }}</v-list-item-subtitle>
                </v-list-item>
              </v-list>
              <div v-if="draft.items.length === 0" class="text-caption pa-3">{{ t('dev.noComponentItems') }}</div>
            </div>
            <div class="component-item-pane">
              <template v-if="selectedItem">
                <v-text-field v-model="selectedItem.name" :label="t('dev.name')" variant="outlined" density="compact" class="mb-2" />
                <v-switch v-model="selectedItem.enabled" :label="t('dev.enabled')" color="primary" hide-details density="compact" class="mb-2" />
                <ParameterEditor
                  :parameters="selectedItem.parameters"
                  :model-value="selectedItemValues"
                  @update:parameter="onSelectedItemParameter"
                />
                <v-btn color="error" variant="text" prepend-icon="mdi-delete" class="mt-3" data-testid="component-remove-item" @click="removeSelectedItem">
                  {{ t('dev.removeComponentItem') }}
                </v-btn>
              </template>
              <div v-else class="text-caption pa-4">{{ t('dev.selectComponentItem') }}</div>
            </div>
          </div>
          <ParameterEditor v-else :parameters="draft.parameters" :model-value="componentValues" @update:parameter="onComponentParameter" />
        </template>
      </v-card-text>
      <v-card-actions>
        <v-btn variant="text" :disabled="loading || saving" @click="model = false">{{ t('dev.cancel') }}</v-btn>
        <v-spacer />
        <v-btn color="primary" variant="flat" :loading="saving" :disabled="loading || !draft" data-testid="component-save" @click="save">
          {{ t('dev.save') }}
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>

  <v-dialog v-model="addItemDialog" max-width="720" scrollable>
    <v-card>
      <v-card-title>{{ t('dev.addComponentItem') }}</v-card-title>
      <v-card-text>
        <v-list max-height="480" class="type-list" density="compact">
          <v-list-item v-for="type in draft?.itemTypes ?? []" :key="type.typeName" @click="chooseItemType(type)">
            <v-list-item-title>{{ type.displayName }}</v-list-item-title>
            <v-list-item-subtitle>{{ type.typeName }}</v-list-item-subtitle>
          </v-list-item>
        </v-list>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" @click="addItemDialog = false">{{ t('dev.cancel') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { notify } from '@/notifications';
import ParameterEditor from '@/components/ParameterEditor.vue';
import { getComponentSettingsGateway, type ComponentSettingsSource } from '@/services/componentSettingsGateway';
import type { ComponentSettingDto, SettingPluginTypeDto, SettingResourceDto } from '@/types/settings';
import { obsoleteComponentDiagnostics, resourceFromType, unconfiguredComponentResources } from '@/utils/componentSettings';
import { updateSettingParameter } from '@/utils/settingParameters';

const props = defineProps<{
  modelValue: boolean;
  source: ComponentSettingsSource;
  typeName: string;
}>();
const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  saved: [component: ComponentSettingDto];
}>();
const { t } = useI18n();

const model = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit('update:modelValue', value)
});
const draft = ref<ComponentSettingDto | null>(null);
const selectedItem = ref<SettingResourceDto | null>(null);
const loading = ref(false);
const saving = ref(false);
const addItemDialog = ref(false);
let loadGeneration = 0;

const componentValues = computed<Record<string, string>>(() =>
  Object.fromEntries((draft.value?.parameters ?? []).map((parameter) => [parameter.name, parameter.value])));
const selectedItemValues = computed<Record<string, string>>(() =>
  Object.fromEntries((selectedItem.value?.parameters ?? []).map((parameter) => [parameter.name, parameter.value])));

function messageOf(reason: unknown) {
  return reason instanceof Error ? reason.message : String(reason);
}

async function load() {
  if (!props.typeName) return;
  const generation = ++loadGeneration;
  loading.value = true;
  draft.value = null;
  selectedItem.value = null;
  try {
    const component = await getComponentSettingsGateway(props.source).get(props.typeName);
    if (generation !== loadGeneration) return;
    draft.value = component;
    selectedItem.value = component.isList ? component.items[0] ?? null : null;
  } catch (reason) {
    if (generation !== loadGeneration) return;
    notify('error', messageOf(reason));
    model.value = false;
  } finally {
    if (generation === loadGeneration) loading.value = false;
  }
}

watch([model, () => props.typeName], ([open, typeName]) => {
  if (open && typeName) void load();
  else if (!open) {
    loadGeneration++;
    loading.value = false;
    saving.value = false;
    addItemDialog.value = false;
  }
}, { immediate: true });

function onComponentParameter(name: string, value: string) {
  if (!draft.value) return;
  draft.value.parameters = updateSettingParameter(draft.value.parameters, name, value);
}

function onSelectedItemParameter(name: string, value: string) {
  if (!selectedItem.value) return;
  selectedItem.value.parameters = updateSettingParameter(selectedItem.value.parameters, name, value);
}

function chooseItemType(type: SettingPluginTypeDto) {
  if (!draft.value) return;
  const item = resourceFromType(type, type.displayName);
  draft.value.items.push(item);
  selectedItem.value = item;
  addItemDialog.value = false;
}

function removeSelectedItem() {
  if (!selectedItem.value || !draft.value) return;
  const index = draft.value.items.findIndex((item) => item === selectedItem.value);
  if (index >= 0) draft.value.items.splice(index, 1);
  selectedItem.value = draft.value.items[Math.min(index, draft.value.items.length - 1)] ?? null;
}

async function save() {
  if (!draft.value || saving.value) return;
  const missing = unconfiguredComponentResources(draft.value);
  if (missing.length > 0 && !window.confirm(t('dev.componentResourceWarning', {
    count: missing.length,
    fields: missing.join('\n')
  }))) return;
  const obsolete = obsoleteComponentDiagnostics(draft.value.diagnostics);
  if (obsolete.length > 0 && !window.confirm(`The XML contains parameters no longer present in the DLL:\n\n${obsolete.join('\n')}\n\nSave and remove them?`)) return;
  saving.value = true;
  try {
    const saved = await getComponentSettingsGateway(props.source).save(draft.value.typeName, {
      parameters: draft.value.parameters,
      items: draft.value.items
    });
    draft.value = saved;
    notify('info', t('dev.componentSaved'));
    emit('saved', saved);
    model.value = false;
  } catch (reason) {
    notify('error', messageOf(reason));
  } finally {
    saving.value = false;
  }
}
</script>

<style scoped>
.resource-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 12px;
  font-weight: 700;
  color: #526b8f;
  text-transform: uppercase;
  letter-spacing: .03em;
  border-bottom: 1px solid #e2eaf5;
}
.type-list { border: 1px solid #d7e0ee; border-radius: 8px; }
.component-list-layout { display: grid; grid-template-columns: 300px minmax(0, 1fr); gap: 18px; min-height: 360px; }
.component-list-pane { border-right: 1px solid #e2eaf5; padding-right: 14px; }
.component-items { max-height: 430px; overflow: auto; }
.component-item-pane { min-width: 0; padding: 2px 4px; }
@media (max-width: 760px) {
  .component-list-layout { grid-template-columns: 1fr; }
  .component-list-pane { border-right: 0; border-bottom: 1px solid #e2eaf5; padding: 0 0 12px; }
}
</style>
