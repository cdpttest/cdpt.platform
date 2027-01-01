<template>
  <v-dialog v-model="model" max-width="780" :persistent="executionStore.busy">
    <v-card>
      <v-card-title class="text-h6">{{ t('startDialog.title') }}</v-card-title>
      <v-card-text>
        <p class="mb-4">{{ t('startDialog.instructions') }}</p>

        <form @submit.prevent="fetchPlans">
          <v-row>
            <v-col cols="12" md="6">
              <v-text-field
                ref="snRef"
                v-model="serialNumber"
                :label="t('startDialog.serialNumber')"
                variant="outlined"
                density="comfortable"
                :disabled="executionStore.busy"
                :rules="[required]"
                autofocus
                @keydown.enter.prevent="focusProductCode"
              />
            </v-col>
            <v-col cols="12" md="6">
              <v-text-field
                ref="productRef"
                v-model="productCode"
                :label="t('startDialog.productCode')"
                variant="outlined"
                density="comfortable"
                :disabled="executionStore.busy"
                :rules="[required]"
              />
            </v-col>
          </v-row>
          <v-btn
            type="submit"
            color="primary"
            :loading="loading"
            :disabled="!identityValid || executionStore.locked || loading"
            data-testid="dut-lookup-submit"
          >
            {{ lookupError ? t('startDialog.retryLookup') : t('startDialog.fetchPlans') }}
          </v-btn>
        </form>
        <p class="text-caption mt-2 mb-4">{{ t('startDialog.matchingHint') }}</p>

        <v-alert v-if="lookupError" type="error" variant="tonal" class="mb-4" data-testid="dut-lookup-error">
          <div class="font-weight-medium">{{ t('startDialog.lookupFailed') }}</div>
          <div class="text-body-2">{{ lookupError }}</div>
          <div class="text-caption mt-1">{{ t('startDialog.lookupRetryHint') }}</div>
        </v-alert>

        <v-sheet v-if="lookup" class="dut-preview pa-3 mb-4" rounded="lg" variant="tonal" data-testid="dut-preview">
          <div class="text-subtitle-2 mb-2">{{ t('startDialog.dutInfo') }}</div>
          <div class="dut-preview-grid">
            <div>
              <span class="text-caption">{{ t('startDialog.serialNumber') }}</span>
              <div data-testid="dut-preview-serial">{{ lookup.snapshot.serialNumber }}</div>
            </div>
            <div>
              <span class="text-caption">{{ t('startDialog.productCode') }}</span>
              <div data-testid="dut-preview-product">{{ lookup.snapshot.productCode }}</div>
            </div>
            <div>
              <span class="text-caption">{{ t('startDialog.dutSource') }}</span>
              <div data-testid="dut-preview-source">{{ lookup.snapshot.source }}</div>
            </div>
            <div>
              <span class="text-caption">{{ t('startDialog.dutRetrievedAt') }}</span>
              <div data-testid="dut-preview-retrieved-at">{{ formatTimestamp(lookup.snapshot.retrievedAt) }}</div>
            </div>
            <div v-if="lookup.snapshot.upstreamRevision">
              <span class="text-caption">{{ t('startDialog.dutUpstreamRevision') }}</span>
              <div data-testid="dut-preview-revision">{{ lookup.snapshot.upstreamRevision }}</div>
            </div>
            <div>
              <span class="text-caption">{{ t('startDialog.dutExpiresAt') }}</span>
              <div data-testid="dut-preview-expires-at">{{ formatTimestamp(lookup.expiresAt) }}</div>
            </div>
          </div>
          <div class="text-caption mt-3 mb-1">{{ t('startDialog.dutAttributes') }}</div>
          <div v-if="attributeEntries.length" class="dut-attributes" data-testid="dut-preview-attributes">
            <div v-for="[key, value] in attributeEntries" :key="key" class="dut-attribute" :data-testid="`dut-attribute-${key}`">
              <span class="dut-attribute-key">{{ key }}</span>
              <span class="dut-attribute-value">{{ formatDutAttribute(value) }}</span>
            </div>
          </div>
          <div v-else class="text-body-2" data-testid="dut-preview-no-attributes">{{ t('startDialog.dutNoAttributes') }}</div>
          <div class="text-caption mt-2">{{ t('startDialog.dutReadOnlyHint') }}</div>
        </v-sheet>

        <v-select
          v-if="fetched && plans.length"
          v-model="selectedPlanId"
          :items="planItems"
          item-title="title"
          item-value="value"
          :label="t('startDialog.tapPlan')"
          variant="outlined"
          density="comfortable"
          :disabled="executionStore.locked"
          class="mb-2"
        />
        <div v-if="selectedPlan" class="plan-details mb-4">
          <v-chip size="small" variant="tonal" class="mr-2">{{ selectedPlan.fileName }}</v-chip>
          <v-chip size="small" variant="tonal" class="mr-2">{{ selectedPlan.stepCount }} {{ t('startDialog.steps') }}</v-chip>
        </div>

        <v-alert v-if="fetched && !plans.length" type="warning" variant="tonal" class="mb-4">
          {{ t('startDialog.noMatch') }}
        </v-alert>

        <v-sheet class="profile-summary pa-3" rounded="lg" variant="tonal">
          <div class="text-caption mb-1">{{ t('startDialog.profile') }}</div>
          <v-select
            :model-value="executionStore.selectedProfileId"
            :items="executionStore.profiles"
            item-title="name"
            item-value="id"
            :label="t('startDialog.profile')"
            variant="outlined"
            density="compact"
            hide-details
            :disabled="executionStore.locked || executionStore.busy"
            @update:model-value="onProfileChange"
          />
        </v-sheet>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn variant="text" :disabled="executionStore.busy" @click="model = false">{{ t('startDialog.cancel') }}</v-btn>
        <v-btn color="success" variant="flat" :loading="executionStore.busy" :disabled="!canStart" data-testid="start-run-confirm" @click="start">{{ t('startDialog.start') }}</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { notify } from '@/notifications';
import { useI18n } from 'vue-i18n';
import type { TapPlanDefinition } from '@/types/execution';
import type { DutInfoLookupResponse } from '@/types/backend';
import { useExecutionStore } from '@/stores/execution';
import { formatDutAttribute } from '@/utils/dutInfo';

interface Props {
  modelValue: boolean;
}

const props = defineProps<Props>();
const { t } = useI18n();
const executionStore = useExecutionStore();

const emit = defineEmits<{
  'update:modelValue': [value: boolean];
}>();

const model = computed({
  get: () => props.modelValue,
  set: (value: boolean) => emit('update:modelValue', value)
});

const serialNumber = ref('');
const productCode = ref('');
const selectedPlanId = ref('');
const plans = ref<TapPlanDefinition[]>([]);
const loading = ref(false);
const fetched = ref(false);
const error = ref('');
const lookup = ref<DutInfoLookupResponse | null>(null);
const lookupError = ref('');
const signedOutByExpiry = () => executionStore.accessMode === 'RemoteAuthenticated' && !executionStore.authenticated;
watch(error, (message) => {
  if (!message || signedOutByExpiry()) return;
  notify('error', message);
});
const snRef = ref();
const productRef = ref();
let lookupVersion = 0;

const planItems = computed(() => plans.value.map((plan) => ({
  title: plan.name,
  value: plan.id
})));
const selectedPlan = computed(() => plans.value.find((plan) => plan.id === selectedPlanId.value));
const identityValid = computed(() => !!serialNumber.value.trim() && !!productCode.value.trim());
const attributeEntries = computed(() => lookup.value ? Object.entries(lookup.value.snapshot.attributes) : []);
const pendingMatches = computed(() => executionStore.pendingStartMatches({
  serialNumber: serialNumber.value.trim(),
  productCode: productCode.value.trim(),
  planId: selectedPlan.value?.id ?? selectedPlanId.value,
  profileId: executionStore.selectedProfileId
}));
const canStart = computed(() => identityValid.value
  && !!lookup.value
  && fetched.value
  && !loading.value
  && !executionStore.busy
  && !executionStore.restoring
  && (!executionStore.locked || pendingMatches.value)
  && !!executionStore.currentProfile
  && !!selectedPlan.value);
const required = (value: string) => !!value?.trim() || t('startDialog.required');

function invalidatePlans() {
  lookupVersion++;
  loading.value = false;
  fetched.value = false;
  plans.value = [];
  selectedPlanId.value = '';
  error.value = '';
  lookup.value = null;
  lookupError.value = '';
}

watch([serialNumber, productCode], invalidatePlans, { flush: 'sync' });

watch(model, (opened) => {
  invalidatePlans();
  if (opened) {
    serialNumber.value = '';
    productCode.value = '';
    void executionStore.loadProfiles();
    setTimeout(() => snRef.value?.focus(), 20);
  }
});

function focusProductCode() {
  productRef.value?.focus();
}

async function onProfileChange(profileId: string) {
  if (!profileId || executionStore.locked) return;
  error.value = '';
  try {
    await executionStore.selectProfile(profileId);
  } catch (reason) {
    if (signedOutByExpiry()) return;
    error.value = reason instanceof Error ? reason.message : String(reason);
  }
}

async function fetchPlans() {
  if (!identityValid.value || loading.value || executionStore.locked) return;
  invalidatePlans();
  const version = lookupVersion;
  loading.value = true;
  try {
    const lookupResult = await executionStore.lookupDutInfo({
      serialNumber: serialNumber.value.trim(),
      productCode: productCode.value.trim()
    });
    if (version !== lookupVersion || !model.value) return;
    lookup.value = lookupResult;
    const result = await executionStore.searchPlans(lookupResult.snapshot.productCode);
    if (version !== lookupVersion || !model.value) return;
    plans.value = result;
    selectedPlanId.value = result[0]?.id ?? '';
    fetched.value = true;
  } catch (reason) {
    if (signedOutByExpiry()) return;
    if (version !== lookupVersion) return;
    const message = reason instanceof Error ? reason.message : String(reason);
    if (!lookup.value) {
      // Lookup failed: keep the dialog open so the operator can retry or change the inputs.
      lookupError.value = message;
    } else {
      error.value = message;
    }
  } finally {
    if (version === lookupVersion) loading.value = false;
  }
}

function formatTimestamp(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
}

async function start() {
  if (!canStart.value || !selectedPlan.value || !lookup.value) return;
  error.value = '';
  const input = {
    serialNumber: serialNumber.value.trim(),
    productCode: productCode.value.trim(),
    planId: selectedPlan.value.id,
    profileId: executionStore.selectedProfileId,
    dutLookup: lookup.value
  };
  // Starting is a background operation once the operator confirms. Return to
  // the execution page immediately so the progress area can show loading and
  // the eventual run or error in place.
  model.value = false;
  try {
    await executionStore.startRun(input);
  } catch (reason) {
    // Start failures are shown in the progress status and the error toast.
    if (signedOutByExpiry()) return;
    if (executionStore.startupError) return;
    error.value = reason instanceof Error ? reason.message : String(reason);
  }
}
</script>

<style scoped>
.profile-summary {
  background: #eef4ff;
  border: 1px solid #c7d7f2;
}

.dut-preview {
  background: #f4f8f4;
  border: 1px solid #cfe0cf;
}

.dut-preview-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 8px 16px;
}

.dut-attributes {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.dut-attribute {
  display: flex;
  gap: 8px;
  word-break: break-word;
}

.dut-attribute-key {
  min-width: 140px;
  color: rgba(0, 0, 0, 0.6);
}

.dut-attribute-value {
  white-space: pre-wrap;
}

.plan-details {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}
</style>
