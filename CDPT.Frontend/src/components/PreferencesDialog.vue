<template>
  <v-dialog v-model="model" max-width="560">
    <v-card>
      <v-card-title>{{ t('app.appearance') }}</v-card-title>
      <v-card-text>
        <v-select
          :label="t('app.language')"
          :items="languageItems"
          item-title="title"
          item-value="value"
          :model-value="locale"
          variant="outlined"
          density="comfortable"
          @update:model-value="onLocaleChange"
        />
        <div class="text-caption mb-2">{{ t('app.theme') }}</div>
        <div class="theme-grid">
          <button
            v-for="name in appearance.themes"
            :key="name"
            type="button"
            class="theme-card"
            :class="{ active: appearance.theme === name }"
            @click="selectTheme(name)"
          >
            <span class="theme-swatch" :style="{ background: swatch(name) }" />
            <span>{{ t(`themes.${name}`) }}</span>
          </button>
        </div>
        <v-divider class="my-5" />
        <div class="text-subtitle-2 mb-3">{{ t('settings.resultPreferences') }}</div>
        <v-switch
          v-model="settingsStore.settings.showLastCycleOnly"
          :label="t('settings.showLastCycleOnly')"
          :hint="t('settings.showLastCycleOnlyHint')"
          persistent-hint
          color="primary"
          density="compact"
          class="mb-4"
          data-testid="last-cycle-result-preference"
        />
        <v-divider class="my-5" />
        <div class="text-subtitle-2 mb-3">{{ t('settings.runtimePreferences') }}</div>
        <v-switch
          v-model="settingsStore.settings.showLogs"
          :label="t('settings.showLogs')"
          color="primary"
          density="compact"
          hide-details
          class="mb-2"
        />
        <v-select
          v-model="settingsStore.settings.logLevel"
          :items="logLevels"
          :label="t('settings.logLevel')"
          :disabled="!settingsStore.settings.showLogs"
          variant="outlined"
          density="comfortable"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" @click="model = false">{{ t('settings.close') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { useTheme } from 'vuetify';
import { setLocale } from '@/i18n';
import { useAppearanceStore, type AppearanceTheme } from '@/stores/appearance';
import { useSettingsStore } from '@/stores/settings';
import type { LogLevel } from '@/types/execution';

const props = defineProps<{ modelValue: boolean }>();
const emit = defineEmits<{ 'update:modelValue': [value: boolean] }>();
const { t, locale } = useI18n();
const theme = useTheme();
const appearance = useAppearanceStore();
const settingsStore = useSettingsStore();
const logLevels: LogLevel[] = ['Trace', 'Debug', 'Information', 'Warning', 'Error', 'Critical'];

const model = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit('update:modelValue', value)
});

const languageItems = computed(() => [
  { title: t('app.english'), value: 'en' },
  { title: t('app.chinese'), value: 'zh-CN' }
]);

const gradients: Record<AppearanceTheme, string> = {
  'cdpt-blue': 'linear-gradient(90deg, #3b6f99 0%, #4682B4 55%, #3a6d95 100%)',
  industrial: 'linear-gradient(90deg, #374151 0%, #64748b 55%, #475569 100%)',
  fresh: 'linear-gradient(90deg, #76BEDB 0%, #87CEEB 55%, #7FC5E4 100%)',
  orange: 'linear-gradient(90deg, #F58A63 0%, #FF9A75 55%, #FFB295 100%)'
};

function applyTheme(name: AppearanceTheme) {
  theme.global.name.value = name;
}

function selectTheme(name: AppearanceTheme) {
  appearance.setTheme(name);
  applyTheme(name);
}

function swatch(name: AppearanceTheme) {
  return gradients[name];
}

function onLocaleChange(value: string) {
  if (value === 'en' || value === 'zh-CN') setLocale(value);
}

watch(() => appearance.theme, (name) => applyTheme(name), { immediate: true });
</script>

<style scoped>
.theme-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.theme-card {
  display: flex;
  align-items: center;
  gap: 8px;
  border: 1px solid #d7e0ee;
  background: #fff;
  border-radius: 8px;
  padding: 8px;
  cursor: pointer;
  font-size: 13px;
  text-align: left;
}

.theme-card.active {
  border: 2px solid rgb(var(--v-theme-primary));
}

.theme-swatch {
  width: 42px;
  height: 24px;
  border-radius: 4px;
  display: inline-block;
}
</style>
