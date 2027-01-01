<template>
  <v-dialog v-model="model" max-width="760" scrollable>
    <v-card>
      <v-card-title class="d-flex align-center">
        <span>{{ directoryOnly ? t('dev.selectDirectory') : t('dev.selectFile') }}</span>
        <v-spacer />
        <v-btn icon variant="text" @click="model = false"><v-icon>mdi-close</v-icon></v-btn>
      </v-card-title>
      <v-card-subtitle class="text-caption">{{ currentPath || t('dev.fileBrowserRoot') }}</v-card-subtitle>
      <v-card-text class="file-browser pa-0">
        <v-list density="compact" nav>
          <v-list-item v-if="parentPath" prepend-icon="mdi-arrow-up" @click="open(parentPath)">
            <v-list-item-title>..</v-list-item-title>
          </v-list-item>
          <v-list-item
            v-for="entry in entries"
            :key="entry.fullPath"
            :prepend-icon="entry.isDirectory ? 'mdi-folder' : 'mdi-file-outline'"
            @click="entry.isDirectory ? open(entry.fullPath) : choose(entry.fullPath)"
          >
            <v-list-item-title>{{ entry.name }}</v-list-item-title>
            <v-list-item-subtitle v-if="!entry.isDirectory">{{ entry.size }} bytes</v-list-item-subtitle>
          </v-list-item>
          <v-list-item v-if="error" :title="error" />
        </v-list>
      </v-card-text>
      <v-card-actions>
        <v-btn variant="text" :disabled="!currentPath" @click="choose(currentPath)">
          {{ directoryOnly ? t('dev.useThisDirectory') : t('dev.selectFile') }}
        </v-btn>
        <v-spacer />
        <v-btn variant="text" @click="model = false">{{ t('dev.cancel') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { authoringApi } from '@/services/authoringApi';
import type { AuthoringFileEntry } from '@/types/authoring';

const props = withDefaults(defineProps<{
  modelValue: boolean;
  initialPath?: string | null;
  directoryOnly?: boolean;
}>(), {
  initialPath: '',
  directoryOnly: false
});
const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  select: [path: string];
}>();

const { t } = useI18n();
const model = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit('update:modelValue', value)
});
const entries = ref<AuthoringFileEntry[]>([]);
const currentPath = ref('');
const error = ref('');
const parentPath = ref('');

watch(() => props.modelValue, (opened) => {
  if (opened) void load(initialDirectory());
});

function initialDirectory() {
  const path = (props.initialPath || '').trim();
  if (!path) return '';
  if (props.directoryOnly) return path;
  return path.replace(/[\\/][^\\/]*$/, '');
}

async function load(path: string) {
  error.value = '';
  try {
    const list = await authoringApi.listFiles(path);
    entries.value = list;
    currentPath.value = path || '';
    const directory = path.replace(/[\\/][^\\/]*$/, '');
    parentPath.value = currentPath.value && directory !== currentPath.value ? directory : '';
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : String(reason);
  }
}

function open(path: string) {
  void load(path);
}

function choose(path: string) {
  if (!path) return;
  emit('select', path);
  model.value = false;
}
</script>

<style scoped>
.file-browser {
  max-height: 440px;
  overflow: auto;
}
</style>
