<template>
  <v-menu v-model="menuOpen" location="bottom end" :close-on-content-click="false">
    <template #activator="{ props: activatorProps }">
      <v-btn
        v-bind="activatorProps"
        variant="text"
        class="header-action"
        prepend-icon="mdi-cog"
        data-testid="settings-button"
        :disabled="disabled"
        :loading="loading"
      >
        {{ t('settings.title') }}
      </v-btn>
    </template>
    <v-list density="compact" min-width="280" data-testid="settings-menu">
      <v-list-subheader>{{ t('dev.componentSettings') }}</v-list-subheader>
      <v-list-item v-if="loading && components.length === 0">
        <v-list-item-title>{{ t('settings.loadingComponents') }}</v-list-item-title>
      </v-list-item>
      <v-list-item v-else-if="components.length === 0">
        <v-list-item-title>{{ t('settings.noComponents') }}</v-list-item-title>
      </v-list-item>
      <v-list-item
        v-for="component in components"
        :key="component.typeName"
        :data-testid="`settings-menu-item-${component.typeName}`"
        @click="choose(component.typeName)"
      >
        <template #prepend><v-icon size="18">mdi-cog-outline</v-icon></template>
        <v-list-item-title>{{ component.displayName }}</v-list-item-title>
        <v-list-item-subtitle>{{ component.groupName }}</v-list-item-subtitle>
      </v-list-item>
    </v-list>
  </v-menu>

  <ComponentSettingsDialog
    v-model="dialogOpen"
    :source="source"
    :type-name="selectedTypeName"
    @saved="onSaved"
  />
</template>

<script setup lang="ts">
import { ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import ComponentSettingsDialog from '@/components/ComponentSettingsDialog.vue';
import { notify } from '@/notifications';
import { getComponentSettingsGateway, type ComponentSettingsSource } from '@/services/componentSettingsGateway';
import type { ComponentSettingDto, ComponentSettingSummaryDto } from '@/types/settings';

const props = withDefaults(defineProps<{
  source: ComponentSettingsSource;
  disabled?: boolean;
}>(), { disabled: false });
const emit = defineEmits<{ saved: [component: ComponentSettingDto] }>();
const { t } = useI18n();

const menuOpen = ref(false);
const dialogOpen = ref(false);
const loading = ref(false);
const components = ref<ComponentSettingSummaryDto[]>([]);
const selectedTypeName = ref('');

async function refreshList() {
  loading.value = true;
  try {
    components.value = await getComponentSettingsGateway(props.source).list();
  } catch (reason) {
    notify('error', reason instanceof Error ? reason.message : String(reason));
  } finally {
    loading.value = false;
  }
}

watch(menuOpen, (open) => {
  if (!open) return;
  if (props.disabled) {
    menuOpen.value = false;
    return;
  }
  void refreshList();
});
watch(() => props.disabled, (disabled) => {
  if (disabled) menuOpen.value = false;
});

function choose(typeName: string) {
  selectedTypeName.value = typeName;
  menuOpen.value = false;
  dialogOpen.value = true;
}

function onSaved(component: ComponentSettingDto) {
  emit('saved', component);
  void refreshList();
}
</script>

<style scoped>
.header-action {
  color: #ffffff;
  text-transform: none;
}
</style>
