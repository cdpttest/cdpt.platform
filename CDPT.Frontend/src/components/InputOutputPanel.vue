<template>
  <v-dialog :model-value="modelValue" max-width="960" @update:model-value="(value: boolean) => emit('update:modelValue', value)">
    <v-card>
      <v-card-title class="d-flex align-center">
        <span>{{ t('dev.inputOutputOverview') }}</span>
        <v-spacer />
        <v-btn icon variant="text" size="small" @click="emit('update:modelValue', false)">
          <v-icon>mdi-close</v-icon>
        </v-btn>
      </v-card-title>
      <v-card-text>
        <v-text-field
          v-model="search"
          :placeholder="t('dev.searchInputOutput')"
          prepend-inner-icon="mdi-magnify"
          variant="outlined"
          density="compact"
          hide-details
          class="mb-3"
        />
        <v-tabs v-model="tab" density="compact" class="mb-2">
          <v-tab value="links">{{ t('dev.outputBindings') }} ({{ links.length }})</v-tab>
          <v-tab value="references">{{ t('dev.inputReferences') }} ({{ references.length }})</v-tab>
        </v-tabs>
        <v-window v-model="tab">
          <v-window-item value="links">
            <div v-if="!filteredLinks.length" class="text-medium-emphasis text-body-2 py-6 text-center">{{ t('dev.noOutputBindings') }}</div>
            <v-table v-else density="compact" class="io-table">
              <thead>
                <tr>
                  <th>{{ t('dev.input') }}</th>
                  <th>{{ t('dev.output') }}</th>
                  <th>{{ t('dev.availability') }}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                <tr v-for="link in filteredLinks" :key="`${link.inputStepId}|${link.inputMember}`">
                  <td>
                    <button class="link-button" @click="emit('locate', link.inputStepId)">
                      {{ link.inputDisplayName }}
                    </button>
                    <div class="text-caption text-medium-emphasis">{{ link.inputMember }}</div>
                  </td>
                  <td>
                    <button class="link-button" @click="emit('locate', link.outputStepId)">{{ link.outputDisplayName }}</button>
                    <div class="text-caption text-medium-emphasis">{{ link.outputStepPath }}</div>
                  </td>
                  <td>{{ link.availability || '—' }}</td>
                  <td class="text-right">
                    <v-btn size="x-small" variant="text" icon="mdi-crosshairs-gps" @click="emit('locate', link.outputStepId)" />
                  </td>
                </tr>
              </tbody>
            </v-table>
          </v-window-item>
          <v-window-item value="references">
            <div v-if="!filteredReferences.length" class="text-medium-emphasis text-body-2 py-6 text-center">{{ t('dev.noInputReferences') }}</div>
            <v-table v-else density="compact" class="io-table">
              <thead>
                <tr>
                  <th>{{ t('dev.input') }}</th>
                  <th>{{ t('dev.source') }}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                <tr v-for="reference in filteredReferences" :key="`${reference.stepId}|${reference.member}`">
                  <td>
                    <button class="link-button" @click="emit('locate', reference.stepId)">{{ reference.displayName }}</button>
                    <div class="text-caption text-medium-emphasis">{{ reference.member }}</div>
                  </td>
                  <td>
                    <template v-if="reference.connected">
                      <button class="link-button" @click="reference.sourceStepId && emit('locate', reference.sourceStepId)">
                        {{ reference.sourceDisplayName }}
                      </button>
                      <div class="text-caption text-medium-emphasis">{{ reference.sourceStepPath }}</div>
                    </template>
                    <span v-else class="text-caption text-medium-emphasis">{{ t('dev.inputNotBound') }}</span>
                  </td>
                  <td class="text-right">
                    <v-btn
                      v-if="reference.sourceStepId"
                      size="x-small"
                      variant="text"
                      icon="mdi-crosshairs-gps"
                      @click="reference.sourceStepId && emit('locate', reference.sourceStepId)"
                    />
                  </td>
                </tr>
              </tbody>
            </v-table>
          </v-window-item>
        </v-window>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" @click="emit('update:modelValue', false)">{{ t('dev.close') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';
import type { AuthoringInputOutputLink, AuthoringInputReference } from '@/types/authoring';

const props = defineProps<{
  modelValue: boolean;
  links: AuthoringInputOutputLink[];
  references: AuthoringInputReference[];
}>();

const emit = defineEmits<{
  'update:modelValue': [value: boolean];
  locate: [stepId: string];
}>();

const { t } = useI18n();
const tab = ref<'links' | 'references'>('links');
const search = ref('');

const filteredLinks = computed(() => filter(props.links, (link) =>
  `${link.inputDisplayName} ${link.inputMember} ${link.outputDisplayName} ${link.outputStepPath} ${link.outputMember}`));
const filteredReferences = computed(() => filter(props.references, (reference) =>
  `${reference.displayName} ${reference.member} ${reference.sourceDisplayName ?? ''} ${reference.sourceStepPath ?? ''} ${reference.sourceMember ?? ''}`));

function filter<T>(items: T[], text: (item: T) => string) {
  const needle = search.value.trim().toLowerCase();
  return needle ? items.filter((item) => text(item).toLowerCase().includes(needle)) : items;
}
</script>

<style scoped>
.io-table {
  border: 1px solid #dbe5f1;
  border-radius: 6px;
}

.link-button {
  border: 0;
  background: transparent;
  color: #2563eb;
  padding: 0;
  text-align: left;
  cursor: pointer;
}

.link-button:hover {
  text-decoration: underline;
}
</style>
