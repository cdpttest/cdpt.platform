import { computed, ref, watch } from 'vue';
import { defineStore } from 'pinia';
import type { RuntimeSettings } from '@/types/execution';
import { defaultRuntimeSettings, normalizeRuntimeSettings } from '@/utils/settingsPreferences';

const SETTINGS_KEY = 'cdpt.frontend.settings.v2';

function loadSettings(): RuntimeSettings {
  try {
    const raw = localStorage.getItem(SETTINGS_KEY);
    return raw ? normalizeRuntimeSettings(JSON.parse(raw)) : defaultRuntimeSettings();
  } catch {
    return defaultRuntimeSettings();
  }
}

export const useSettingsStore = defineStore('settings', () => {
  const settings = ref<RuntimeSettings>(loadSettings());
  const persistenceError = ref('');
  const hasStoredSettings = ref(localStorage.getItem(SETTINGS_KEY) !== null);

  watch(
    settings,
    (value) => {
      try {
        localStorage.setItem(SETTINGS_KEY, JSON.stringify(value));
        persistenceError.value = '';
      } catch {
        persistenceError.value = 'Browser settings could not be saved.';
      }
    },
    { deep: true }
  );

  const defaultProfileId = computed(() => settings.value.defaultProfileId);

  function updateSettings(patch: Partial<RuntimeSettings>) {
    settings.value = {
      ...settings.value,
      ...patch
    };
    hasStoredSettings.value = true;
  }

  function setDefaultProfile(profileId?: string) {
    settings.value.defaultProfileId = profileId;
  }

  return {
    settings,
    persistenceError,
    hasStoredSettings,
    defaultProfileId,
    updateSettings,
    setDefaultProfile
  };
});
