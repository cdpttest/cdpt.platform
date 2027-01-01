<template>
  <v-toolbar class="page-header" density="compact" flat>
    <v-toolbar-title class="platform-title">
      <span class="platform-c">C</span><span class="platform-d">D</span><span class="platform-p">P</span><span class="platform-t">T</span> Platform
    </v-toolbar-title>

    <div class="page-status">
      <span>{{ t('execution.stateLabel') }}: {{ state }}</span>
      <span class="status-sep">|</span>
      <span>{{ t('execution.backendLabel') }}: {{ backend }}</span>
    </div>

    <v-spacer />

    <v-menu v-if="appConfig.multiMode" v-model="modeMenu">
      <template #activator="{ props }">
        <v-btn v-bind="props" variant="text" class="header-action" prepend-icon="mdi-swap-horizontal">
          {{ t('app.mode') }}
        </v-btn>
      </template>
      <v-list density="compact">
        <v-list-item
          v-for="option in modeOptions"
          :key="option.route"
          @click="switchMode(option.route)"
        >
          <template #prepend>
            <v-icon :style="{ opacity: route.name === option.route ? 1 : 0 }">mdi-check</v-icon>
          </template>
          <v-list-item-title>{{ option.title }}</v-list-item-title>
        </v-list-item>
      </v-list>
    </v-menu>

    <v-btn variant="text" class="header-action" prepend-icon="mdi-palette-outline" @click="preferencesOpen = true">
      {{ t('app.appearance') }}
    </v-btn>
    <ComponentSettingsManager
      v-if="settingsSource"
      :source="settingsSource"
      :disabled="settingsDisabled"
      @saved="$emit('component-saved', $event)"
    />
    <v-btn
      v-if="showLogout"
      size="small"
      variant="text"
      class="header-action logout-action"
      prepend-icon="mdi-logout"
      data-testid="logout-button"
      @click="$emit('logout')"
    >
      {{ t('app.logout') }}
    </v-btn>
  </v-toolbar>

  <PreferencesDialog v-model="preferencesOpen" />
</template>

<script setup lang="ts">
import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';
import { useRoute, useRouter } from 'vue-router';
import { appConfig } from '@/config';
import PreferencesDialog from '@/components/PreferencesDialog.vue';
import ComponentSettingsManager from '@/components/ComponentSettingsManager.vue';
import type { ComponentSettingDto } from '@/types/settings';

withDefaults(defineProps<{
  state: string;
  backend: string;
  showLogout?: boolean;
  settingsSource?: 'authoring' | 'execution';
  settingsDisabled?: boolean;
}>(), { showLogout: false, settingsSource: undefined, settingsDisabled: false });

defineEmits<{ 'component-saved': [component: ComponentSettingDto]; logout: [] }>();

const { t } = useI18n();
const route = useRoute();
const router = useRouter();
const preferencesOpen = ref(false);
const modeMenu = ref(false);
const modeOptions = computed(() => [
  { route: 'execution' as const, title: t('app.execution') },
  { route: 'development' as const, title: t('app.development') }
]);

function switchMode(name: 'execution' | 'development') {
  modeMenu.value = false;
  if (route.name !== name) void router.push({ name });
}
</script>

<style scoped>
.page-header {
  background: rgb(var(--v-theme-primary));
  color: #ffffff;
  min-height: 48px;
  padding: 0 8px;
}

.platform-title {
  flex: 0 0 auto;
  font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif;
  font-size: 17px;
  font-weight: 800;
  letter-spacing: .01em;
  padding-inline-end: 14px;
}

.platform-c { color: #2563eb; }
.platform-d { color: #f97316; }
.platform-p { color: #22c55e; }
.platform-t { color: #eab308; }

.header-action {
  color: #ffffff;
  text-transform: none;
}

.logout-action {
  margin-inline-start: 2px;
}

.page-status {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
  margin-inline-start: 10px;
  font-size: 13px;
  white-space: nowrap;
}

.status-sep {
  opacity: .55;
}

@media (max-width: 900px) {
  .page-status {
    font-size: 11px;
    white-space: normal;
  }
  .platform-title {
    font-size: 15px;
  }
}
</style>
