import { computed, ref } from 'vue';
import { defineStore } from 'pinia';

export type AppearanceTheme = 'cdpt-blue' | 'industrial' | 'fresh' | 'orange';
const THEME_KEY = 'cdpt.frontend.theme';

const themeGradients: Record<AppearanceTheme, string> = {
  'cdpt-blue': 'linear-gradient(90deg, #3b6f99 0%, #4682B4 55%, #3a6d95 100%)',
  industrial: 'linear-gradient(90deg, #374151 0%, #64748b 55%, #475569 100%)',
  fresh: 'linear-gradient(90deg, #76BEDB 0%, #87CEEB 55%, #7FC5E4 100%)',
  orange: 'linear-gradient(90deg, #F58A63 0%, #FF9A75 55%, #FFB295 100%)'
};

function loadTheme(): AppearanceTheme {
  const value = localStorage.getItem(THEME_KEY) as AppearanceTheme | null;
  return value && value in themeGradients ? value : 'cdpt-blue';
}

export const useAppearanceStore = defineStore('appearance', () => {
  const theme = ref<AppearanceTheme>(loadTheme());
  const gradient = computed(() => themeGradients[theme.value]);

  function setTheme(value: AppearanceTheme) {
    theme.value = value;
    localStorage.setItem(THEME_KEY, value);
  }

  return { theme, gradient, setTheme, themes: Object.keys(themeGradients) as AppearanceTheme[] };
});
