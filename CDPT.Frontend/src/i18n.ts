import { createI18n } from 'vue-i18n';
import en from '@/locales/en';
import zhCN from '@/locales/zh-CN';

const LOCALE_KEY = 'cdpt.frontend.locale';

const savedLocale = localStorage.getItem(LOCALE_KEY);
const browserLocale = navigator.language.toLowerCase().startsWith('zh') ? 'zh-CN' : 'en';

export const i18n = createI18n({
  legacy: false,
  locale: savedLocale || browserLocale,
  fallbackLocale: 'en',
  messages: {
    en,
    'zh-CN': zhCN
  }
});

export function setLocale(locale: 'en' | 'zh-CN') {
  i18n.global.locale.value = locale;
  localStorage.setItem(LOCALE_KEY, locale);
}
