<template>
  <v-container fluid class="pa-4 editor-root">
    <v-card class="mb-3">
      <v-card-text class="d-flex flex-wrap ga-2">
        <v-btn color="primary" prepend-icon="mdi-file-plus">{{ t('editor.newPlan') }}</v-btn>
        <v-btn color="primary" variant="tonal" prepend-icon="mdi-content-save">{{ t('editor.save') }}</v-btn>
        <v-btn color="info" variant="tonal" prepend-icon="mdi-play">{{ t('editor.validate') }}</v-btn>
        <v-btn color="warning" variant="tonal" prepend-icon="mdi-download">{{ t('editor.import') }}</v-btn>
        <v-btn color="secondary" variant="tonal" prepend-icon="mdi-upload">{{ t('editor.export') }}</v-btn>
      </v-card-text>
    </v-card>

    <v-row>
      <v-col cols="12" md="3">
        <v-card height="680">
          <v-card-title class="text-subtitle-1">{{ t('editor.planExplorer') }}</v-card-title>
          <v-divider />
          <v-list density="compact" nav>
            <v-list-item
              v-for="(node, idx) in treeNodes"
              :key="idx"
              :title="node.title"
              :subtitle="node.subtitle"
              :prepend-icon="node.icon"
              :active="selectedNode === node.title"
              @click="selectedNode = node.title"
            />
          </v-list>
        </v-card>
      </v-col>

      <v-col cols="12" md="6">
        <v-card height="680" class="mb-3">
          <v-card-title class="text-subtitle-1">{{ t('editor.stepSequence') }}</v-card-title>
          <v-divider />
          <v-table density="compact" fixed-header height="260">
            <thead>
              <tr>
                <th>#</th>
                <th>{{ t('editor.stepName') }}</th>
                <th>{{ t('editor.stepType') }}</th>
                <th>{{ t('editor.enabled') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(step, idx) in steps" :key="step.id" @click="selectStep(step.id)" :class="selectedStepId === step.id ? 'selected-row' : ''">
                <td>{{ idx + 1 }}</td>
                <td>{{ step.name }}</td>
                <td>{{ step.type }}</td>
                <td>
                  <v-icon :color="step.enabled ? 'success' : 'error'">
                    {{ step.enabled ? 'mdi-check-circle' : 'mdi-close-circle' }}
                  </v-icon>
                </td>
              </tr>
            </tbody>
          </v-table>

          <v-divider />
          <v-card-text>
            <div class="text-subtitle-2 mb-2">{{ t('editor.stepDescription') }}</div>
            <v-textarea
              v-model="selectedStep.description"
              rows="5"
              density="comfortable"
              variant="outlined"
            />
          </v-card-text>
        </v-card>

        <v-card>
          <v-card-title class="text-subtitle-1">{{ t('editor.xmlPreview') }}</v-card-title>
          <v-divider />
          <v-card-text>
            <pre class="xml-preview">{{ xmlPreview }}</pre>
          </v-card-text>
        </v-card>
      </v-col>

      <v-col cols="12" md="3">
        <v-card height="680">
          <v-card-title class="text-subtitle-1">{{ t('editor.propertyGrid') }}</v-card-title>
          <v-divider />
          <v-card-text>
            <v-text-field v-model="selectedStep.name" :label="t('editor.stepName')" density="comfortable" variant="outlined" class="mb-3" />
            <v-select
              v-model="selectedStep.type"
              :items="stepTypes"
              :label="t('editor.stepType')"
              density="comfortable"
              variant="outlined"
              class="mb-3"
            />
            <v-switch v-model="selectedStep.enabled" :label="t('editor.enabled')" inset color="primary" class="mb-3" />
            <v-text-field
              v-model="selectedStep.timeoutMs"
              :label="t('editor.timeout')"
              type="number"
              density="comfortable"
              variant="outlined"
              class="mb-3"
            />
            <v-textarea v-model="selectedStep.parameters" :label="t('editor.parameters')" rows="8" density="comfortable" variant="outlined" />
          </v-card-text>
        </v-card>
      </v-col>
    </v-row>
  </v-container>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';

const { t } = useI18n();

interface EditorStep {
  id: string;
  name: string;
  type: string;
  enabled: boolean;
  timeoutMs: number;
  parameters: string;
  description: string;
}

const treeNodes = [
  { title: 'Test Plan Root', subtitle: 'Main Plan', icon: 'mdi-file-tree' },
  { title: 'Resources', subtitle: 'Instruments', icon: 'mdi-memory' },
  { title: 'Profiles', subtitle: 'DutRight', icon: 'mdi-tune' },
  { title: 'Limits', subtitle: 'LimitSet_A', icon: 'mdi-chart-bell-curve' }
];

const stepTypes = ['ActionStep', 'DelayStep', 'MeasurementStep', 'ValidationStep'];

const steps = ref<EditorStep[]>([
  {
    id: 'step1',
    name: 'SetPaAllOff',
    type: 'ActionStep',
    enabled: true,
    timeoutMs: 3000,
    parameters: '{"channel":"PA_ALL","value":"OFF"}',
    description: 'Turn off all PA channels before initialization.'
  },
  {
    id: 'step2',
    name: 'SetPa10fTest',
    type: 'MeasurementStep',
    enabled: true,
    timeoutMs: 5000,
    parameters: '{"frequency":"10MHz","metric":"Power"}',
    description: 'Measure PA output at 10MHz test profile.'
  },
  {
    id: 'step3',
    name: 'Delay500ms',
    type: 'DelayStep',
    enabled: true,
    timeoutMs: 1000,
    parameters: '{"delayMs":500}',
    description: 'Wait for signal stabilization.'
  }
]);

const selectedNode = ref('Test Plan Root');
const selectedStepId = ref('step1');

const selectedStep = computed(() => steps.value.find((x) => x.id === selectedStepId.value) ?? steps.value[0]);

const xmlPreview = computed(() => {
  return `<TestPlan Name="MODULE_TEST">
  ${steps.value
    .map(
      (s) =>
        `<Step Name="${s.name}" Type="${s.type}" Enabled="${s.enabled}" TimeoutMs="${s.timeoutMs}">${s.parameters}</Step>`
    )
    .join('\n  ')}
</TestPlan>`;
});

function selectStep(stepId: string) {
  selectedStepId.value = stepId;
}
</script>

<style scoped>
.editor-root {
  background: #e9edf5;
  min-height: calc(100vh - 64px);
}

.selected-row {
  background: #dbeafe;
}

.xml-preview {
  white-space: pre-wrap;
  font-size: 12px;
  padding: 10px;
  border-radius: 6px;
  background: #0b1220;
  color: #93c5fd;
}
</style>
