<template>
  <v-app>
    <v-main><router-view /></v-main>

    <v-footer app class="app-footer">
      <div class="footer-line">
        <span class="footer-brand" aria-label="Common Development &amp; Production Test Platform">
          <span class="brand-word"><span class="brand-initial brand-c">C</span>ommon</span>
          <span class="brand-word"><span class="brand-initial brand-d">D</span>evelopment</span>
          <span class="brand-amp">&amp;</span>
          <span class="brand-word"><span class="brand-initial brand-p">P</span>roduction</span>
          <span class="brand-word"><span class="brand-initial brand-t">T</span>est</span>
          <span class="brand-platform">Platform</span>
        </span>
        <span class="footer-version">v{{ appVersion }} | Build: {{ gitCommit }}</span>
      </div>
    </v-footer>
    <NotificationHost />
  </v-app>
</template>

<script setup lang="ts">
import { watch } from 'vue';
import { useTheme } from 'vuetify';
import { useAppearanceStore } from '@/stores/appearance';
import NotificationHost from '@/components/NotificationHost.vue';

const theme = useTheme();
const appearance = useAppearanceStore();
const appVersion = __APP_VERSION__;
const gitCommit = __GIT_COMMIT__;

watch(() => appearance.theme, (name) => { theme.global.name.value = name; }, { immediate: true });
</script>

<style scoped>
.app-footer { min-height: 24px !important; padding: 0 10px !important; background: #eef3f8 !important; border-top: 1px solid #d6e0ec; color: #64748b; }
.footer-line { width: 100%; display: flex; align-items: center; justify-content: space-between; gap: 12px; font-size: 11px; line-height: 1.2; letter-spacing: .01em; }
.footer-brand { display: inline-flex; align-items: baseline; flex-wrap: wrap; gap: 4px; color: #5f6f82; }
.brand-word { white-space: nowrap; }
.brand-initial { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; font-weight: 800; }
.brand-c { color: #2563eb; }
.brand-d { color: #f97316; }
.brand-p { color: #22c55e; }
.brand-t { color: #eab308; }
.brand-amp, .brand-platform { color: #7b8798; }
.footer-version { white-space: nowrap; color: #64748b; }
@media (max-width: 700px) { .footer-line { font-size: 10px; } }
</style>
