<template>
  <v-expansion-panels v-model="openGroups" multiple variant="accordion" class="annotation-editor">
    <v-expansion-panel v-for="group in groups" :key="group.name" :value="group.name">
      <v-expansion-panel-title class="annotation-group-title">{{ group.name }}</v-expansion-panel-title>
      <v-expansion-panel-text>
        <v-row dense>
          <v-col
            v-for="node in group.nodes"
            :key="node.name"
            cols="12"
            :md="node.kind === 'members' ? 12 : 6"
          >
            <div class="annotation-field" :class="{ 'annotation-disabled': !node.enabled }">
              <div class="annotation-label-row">
                <span class="annotation-label">{{ node.displayName }}</span>
                <span v-if="node.unit" class="annotation-unit">[{{ node.unit }}]</span>
                <v-chip v-if="node.readOnly" size="x-small" variant="tonal" class="ml-2">{{ t('dev.readOnly') }}</v-chip>
                <v-tooltip v-if="writeErrorFor(node)" location="top">
                  <template #activator="{ props: tooltipProps }">
                    <v-icon v-bind="tooltipProps" class="annotation-field-error" color="error" size="18">
                      mdi-alert-circle
                    </v-icon>
                  </template>
                  {{ writeErrorFor(node) }}
                </v-tooltip>
                <v-chip v-if="node.kind === 'file' || node.kind === 'directory'" size="x-small" variant="tonal" class="ml-2">{{ t('dev.serverPath') }}</v-chip>
                <v-menu v-if="menuItemsFor(node).length" location="bottom end">
                  <template #activator="{ props }">
                    <v-btn
                      v-bind="props"
                      icon
                      size="x-small"
                      variant="text"
                      :disabled="disabled"
                      :title="t('dev.parameterMenu')"
                      class="annotation-menu-button"
                    >
                      <v-icon size="16">mdi-dots-vertical</v-icon>
                    </v-btn>
                  </template>
                  <v-list density="compact">
                    <template v-for="(item, index) in menuItemsFor(node)" :key="item.key">
                      <v-divider v-if="index > 0 && item.group !== menuItemsFor(node)[index - 1].group" class="my-1" />
                      <v-list-item :disabled="!item.enabled" @click="activateMenuItem(node, item)">
                        <template #prepend>
                          <v-icon v-if="item.icon" size="16">{{ item.icon }}</v-icon>
                        </template>
                        <v-list-item-title>{{ item.label }}</v-list-item-title>
                        <v-list-item-subtitle v-if="item.group && item.group !== 'Parameters'">{{ item.group }}</v-list-item-subtitle>
                      </v-list-item>
                    </template>
                  </v-list>
                </v-menu>
                <v-chip
                  v-if="node.parameterState === 'parameterized'"
                  size="x-small"
                  variant="tonal"
                  color="primary"
                  class="ml-2"
                  :title="node.parameterScopeName ?? undefined"
                >
                  {{ node.parameterName }}
                </v-chip>
                <v-chip
                  v-if="node.isOutput"
                  size="x-small"
                  variant="tonal"
                  color="teal"
                  class="ml-2"
                  :title="node.inputAvailability ? `${node.displayName}: ${node.inputAvailability}` : node.displayName"
                >
                  Output{{ node.outputConsumerCount ? ` · ${node.outputConsumerCount}` : '' }}
                </v-chip>
                <v-chip v-else-if="node.isInput || node.isInputReference" size="x-small" variant="tonal" color="indigo" class="ml-2">
                  Input
                </v-chip>
                <v-tooltip v-if="node.inputOutputReason" location="top">
                  <template #activator="{ props: tooltipProps }">
                    <v-icon v-bind="tooltipProps" size="15" color="warning">mdi-alert-circle-outline</v-icon>
                  </template>
                  {{ node.inputOutputReason }}
                </v-tooltip>
              </div>

              <div v-if="node.inputSourceStepPath && !node.isInputReference" class="annotation-io-source">
                <v-icon size="14">mdi-link-variant</v-icon>
                <span>{{ node.inputSourceStepPath }} / {{ node.inputSourceDisplayName || node.inputSourceMember }}</span>
              </div>

              <InputReferenceEditor
                v-if="node.isInputReference"
                :node="node"
                :disabled="disabled"
                @action="(action) => emit('input-output-action', { node, action })"
              />

              <div v-else-if="node.kind === 'members' && node.members && !node.stringEditable" class="annotation-nested">
                <AnnotationEditor
                  :annotations="node.members"
                  :disabled="disabled || node.readOnly || !node.enabled"
                  :multi-object="multiObject"
                  :path-prefix="pathFor(node)"
                  :write-states="writeStates"
                  :resource-unresolved-names="resourceUnresolvedNames"
                  @update:annotation="(update) => forwardUpdate(node, update)"
                  @resource-selected="(update) => emit('resource-selected', update)"
                  @parameter-action="(payload) => emit('parameter-action', payload)"
                  @input-output-action="(payload) => emit('input-output-action', payload)"
                />
              </div>

              <AnnotationTextField
                v-else-if="node.kind === 'members' && node.stringEditable"
                :model-value="node.value"
                :member="node.name"
                :disabled="disabled || node.readOnly || !node.enabled"
                :write-error="writeErrorFor(node)"
                :write-pending="writePendingFor(node)"
                @update:annotation="(update) => forwardUpdate(node, update)"
              />

              <template v-else-if="node.kind === 'break-condition'">
                <v-checkbox
                  :model-value="node.enabledValueIsEnabled === true"
                  :label="t('dev.breakConditionOverride')"
                  :disabled="disabled || node.readOnly"
                  color="primary"
                  density="compact"
                  hide-details
                  class="mb-1"
                  @update:model-value="(checked: boolean | null) => forwardUpdate(node, {
                    member: node.name,
                    value: checked ? (node.value && node.value !== 'Inherit' ? node.value : 'BreakOnError') : 'Inherit',
                    isEnabled: !!checked
                  })"
                />
                <v-select
                  v-if="node.enabledValueIsEnabled"
                  :model-value="node.value ?? 'BreakOnError'"
                  :items="node.options ?? []"
                  item-title="displayName"
                  item-value="value"
                  :disabled="disabled || node.readOnly"
                  variant="outlined"
                  density="compact"
                  hide-details
                  @update:model-value="(value: string | null) => forwardUpdate(node, { member: node.name, value: value ?? 'BreakOnError', isEnabled: true })"
                />
              </template>

              <template v-else-if="node.kind === 'enabled'">
                <div class="enabled-inline">
                  <v-switch
                    :model-value="node.enabledValueIsEnabled === true"
                    :label="t('dev.enableParameter')"
                    :disabled="disabled || node.readOnly"
                    color="primary"
                    hide-details
                    density="compact"
                    class="enabled-switch"
                    @update:model-value="(value: boolean | null) => forwardUpdate(node, { member: node.name, value: null, isEnabled: !!value })"
                  />
                  <AnnotationValueEditor
                    v-if="node.enabledValue && node.enabledValueIsEnabled"
                    :node="node.enabledValue"
                    :member-name="node.name"
                    :disabled="disabled || node.readOnly"
                    :write-error="writeErrorFor(node)"
                    :write-pending="writePendingFor(node)"
                    @update:annotation="(update) => forwardUpdate(node, update)"
                  />
                </div>
              </template>

              <AnnotationValueEditor
                v-else
                :node="node"
                :member-name="node.name"
                :disabled="disabled || node.readOnly || !node.enabled || node.isInput"
                :write-error="writeErrorFor(node)"
                :write-pending="writePendingFor(node)"
                :resource-unresolved="isResourceUnresolved(node)"
                @update:annotation="(update) => forwardUpdate(node, update)"
                @resource-selected="(update) => emit('resource-selected', { ...update, path: pathFor(node) })"
              />

              <div v-if="node.pictureSource" class="annotation-picture mt-2">
                <img :src="node.pictureSource" :alt="node.pictureDescription ?? node.displayName" />
                <div v-if="node.pictureDescription" class="text-caption">{{ node.pictureDescription }}</div>
              </div>

              <div v-if="node.icons?.some((icon) => icon.startsWith('mdi-'))" class="d-flex ga-1 mt-1">
                <v-chip
                  v-for="icon in node.icons.filter((item) => item.startsWith('mdi-'))"
                  :key="icon"
                  size="x-small"
                  variant="tonal"
                >
                  <v-icon size="14">{{ icon }}</v-icon>
                </v-chip>
              </div>

              <div v-if="node.valueDescription" class="text-caption text-medium-emphasis mt-1">{{ node.valueDescription }}</div>
              <div v-if="node.description" class="text-caption text-medium-emphasis mt-1">{{ node.description }}</div>
              <a v-if="node.helpLink" :href="node.helpLink" target="_blank" rel="noopener" class="text-caption">Help</a>
              <div v-for="error in node.errors" :key="error" class="text-caption text-error mt-1">{{ error }}</div>

              <AnnotationEditor
                v-if="node.forwarded?.length"
                :annotations="node.forwarded"
                :disabled="disabled || node.readOnly"
                :multi-object="multiObject"
                :path-prefix="pathFor(node)"
                :write-states="writeStates"
                :resource-unresolved-names="resourceUnresolvedNames"
                class="mt-2"
                @update:annotation="(update) => forwardUpdate(node, update)"
                @resource-selected="(update) => emit('resource-selected', update)"
                @parameter-action="(payload) => emit('parameter-action', payload)"
                @input-output-action="(payload) => emit('input-output-action', payload)"
              />
            </div>
          </v-col>
        </v-row>
      </v-expansion-panel-text>
    </v-expansion-panel>
    <v-expansion-panel v-if="groups.length === 0" value="empty">
      <v-expansion-panel-title>{{ t('dev.noEditableAnnotations') }}</v-expansion-panel-title>
      <v-expansion-panel-text>{{ t('dev.noEditableAnnotationsHint') }}</v-expansion-panel-text>
    </v-expansion-panel>
  </v-expansion-panels>


</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import type {
  AuthoringAnnotationFieldState,
  AuthoringAnnotationNode,
  AuthoringAnnotationUpdate
} from '@/types/authoring';
import AnnotationValueEditor from '@/components/AnnotationValueEditor.vue';
import AnnotationTextField from '@/components/AnnotationTextField.vue';
import InputReferenceEditor from '@/components/InputReferenceEditor.vue';

defineOptions({ name: 'AnnotationEditor' });

const props = withDefaults(defineProps<{
  annotations: AuthoringAnnotationNode[];
  disabled?: boolean;
  multiObject?: boolean;
  pathPrefix?: string;
  writeStates?: Record<string, AuthoringAnnotationFieldState>;
  resourceUnresolvedNames?: string[];
}>(), {
  disabled: false,
  multiObject: false,
  pathPrefix: '',
  writeStates: () => ({}),
  resourceUnresolvedNames: () => []
});

type ParameterMenuAction = 'parameterize' | 'parameterize-testplan' | 'edit-parameter' | 'unparameterize';
type InputOutputMenuAction = 'assign-output' | 'unassign-output';

interface AnnotationMenuItem {
  key: string;
  label: string;
  icon?: string;
  enabled: boolean;
  group: string;
  action?: ParameterMenuAction | InputOutputMenuAction;
  menuIndex?: number;
}

const emit = defineEmits<{
  'update:annotation': [update: AuthoringAnnotationUpdate];
  'resource-selected': [update: AuthoringAnnotationUpdate];
  'parameter-action': [payload: { node: AuthoringAnnotationNode; action: ParameterMenuAction }];
  'input-output-action': [payload: { node: AuthoringAnnotationNode; action: InputOutputMenuAction | 'bind-input-reference' | 'unbind-input-reference' }];
}>();

const { t } = useI18n();
const openGroups = ref<string[]>([]);
const IGNORED_MEMBERS = new Set([
  'Name', 'Enabled', 'Version', 'Error', 'OpenTap.Description', 'Description'
]);

const groups = computed(() => {
  const grouped = new Map<string, AuthoringAnnotationNode[]>();
  for (const node of props.annotations) {
    if (!node.visible || IGNORED_MEMBERS.has(node.name)) continue;
    if (props.multiObject && node.hideOnMultiSelect) continue;
    const name = node.group || 'General';
    const nodes = grouped.get(name) ?? [];
    nodes.push(node);
    grouped.set(name, nodes);
  }
  return [...grouped.entries()]
    .map(([name, nodes]) => ({
      name,
      nodes: nodes.sort((left, right) => left.order - right.order || left.displayName.localeCompare(right.displayName))
    }))
    .sort((left, right) => left.name.localeCompare(right.name));
});

watch(groups, (value) => {
  const names = value.map((group) => group.name);
  const next = [...openGroups.value];
  for (const name of names) {
    if (!next.includes(name)) next.push(name);
  }
  openGroups.value = next;
}, { immediate: true });



function pathFor(node: AuthoringAnnotationNode): string {
  return props.pathPrefix ? `${props.pathPrefix}.${node.name}` : node.name;
}

function writeErrorFor(node: AuthoringAnnotationNode): string {
  return props.writeStates[pathFor(node)]?.error ?? '';
}

function writePendingFor(node: AuthoringAnnotationNode): boolean {
  return props.writeStates[pathFor(node)]?.pending ?? false;
}

function isResourceUnresolved(node: AuthoringAnnotationNode): boolean {
  return props.resourceUnresolvedNames.includes(pathFor(node));
}

function forwardUpdate(node: AuthoringAnnotationNode, update: AuthoringAnnotationUpdate) {
  // Nested editors already supply their full path. Anything emitted directly by this
  // field still needs the path here.
  emit('update:annotation', update.path ? update : { ...update, path: pathFor(node) });
}

function menuItemsFor(node: AuthoringAnnotationNode): AnnotationMenuItem[] {
  const items: AnnotationMenuItem[] = [];
  if (node.inputOutputCanAssign && !node.isInputReference) {
    items.push({
      key: 'assign-output',
      label: t('dev.bindOutput'),
      icon: 'mdi-link-variant',
      enabled: !props.disabled,
      group: t('dev.inputOutput'),
      action: 'assign-output'
    });
  }
  if (node.inputOutputCanUnassign && !node.isInputReference) {
    items.push({
      key: 'unassign-output',
      label: t('dev.unbindOutput'),
      icon: 'mdi-link-variant-off',
      enabled: !props.disabled,
      group: t('dev.inputOutput'),
      action: 'unassign-output'
    });
  }

  const parameterActionsAllowed = !node.isInput && !node.isInputReference;
  if (parameterActionsAllowed && node.parameterState === 'unparameterized') {
    items.push(
      {
        key: 'parameterize',
        label: t('dev.parameterize'),
        icon: 'mdi-link-variant',
        enabled: !props.disabled,
        group: 'Parameters',
        action: 'parameterize'
      },
      {
        key: 'parameterize-testplan',
        label: t('dev.parameterizeTestPlan'),
        icon: 'mdi-link-variant-plus',
        enabled: !props.disabled,
        group: 'Parameters',
        action: 'parameterize-testplan'
      }
    );
  } else if (node.parameterState === 'parameterized') {
    items.push(
      {
        key: 'edit-parameter',
        label: t('dev.editParameter'),
        icon: 'mdi-pencil',
        enabled: !props.disabled,
        group: 'Parameters',
        action: 'edit-parameter'
      },
      {
        key: 'unparameterize',
        label: t('dev.unparameterize'),
        icon: 'mdi-link-variant-off',
        enabled: !props.disabled,
        group: 'Parameters',
        action: 'unparameterize'
      }
    );
  }

  for (const item of node.menuItems ?? []) {
    if (item.actionId) continue;
    items.push({
      key: `native-${item.id}`,
      label: item.name,
      icon: item.icon ?? undefined,
      enabled: item.enabled && !props.disabled,
      group: item.group || t('dev.outputs'),
      menuIndex: Number(item.id)
    });
  }
  return items;
}

function activateMenuItem(node: AuthoringAnnotationNode, item: AnnotationMenuItem) {
  if (item.action) {
    if (item.action === 'assign-output' || item.action === 'unassign-output')
      emit('input-output-action', { node, action: item.action });
    else
      emit('parameter-action', { node, action: item.action });
    return;
  }
  if (item.menuIndex == null) return;
  forwardUpdate(node, {
    member: node.name,
    value: null,
    operation: 'invokemenu',
    menuIndex: item.menuIndex
  });
}

</script>

<style scoped>
.annotation-editor {
  margin-top: 4px;
}

.annotation-field-error {
  margin-left: 4px;
  cursor: help;
}

.annotation-group-title {
  min-height: 34px;
  font-size: 13px;
  font-weight: 700;
}

.annotation-field {
  margin-bottom: 8px;
}

.enabled-inline {
  display: flex;
  align-items: center;
  gap: 12px;
}

.enabled-switch {
  flex: 0 0 auto;
  max-width: 190px;
}

.enabled-inline > :not(.enabled-switch) {
  flex: 1 1 auto;
  min-width: 0;
}

.annotation-label-row {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-bottom: 2px;
}

.annotation-menu-button {
  margin-inline-start: auto;
}

.annotation-io-source {
  display: flex;
  align-items: center;
  gap: 4px;
  margin: 2px 0 4px;
  color: #4f46e5;
  font-size: 11px;
}

.annotation-label {
  font-size: 12px;
  font-weight: 600;
  color: #334155;
}

.annotation-unit {
  font-size: 11px;
  color: #64748b;
}

.annotation-nested {
  border-left: 2px solid #dbe5f1;
  padding-left: 8px;
  margin-top: 4px;
}

.annotation-readonly {
  padding: 6px 0;
  color: #64748b;
  font-size: 12px;
}

.annotation-disabled {
  opacity: .65;
}

.annotation-picture img {
  max-width: 240px;
  max-height: 160px;
  border: 1px solid #d6e0ec;
  border-radius: 4px;
}

.annotation-collection-table {
  border: 1px solid #d6e0ec;
}

.annotation-collection-actions {
  width: 44px;
  text-align: right;
}
</style>
