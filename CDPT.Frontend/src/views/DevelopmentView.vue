<template>
  <v-container v-if="!tokenPresent" fluid class="login-root fill-height">
    <v-card class="login-card" max-width="430">
      <v-card-title class="text-h6">{{ t('dev.loginTitle') }}</v-card-title>
      <v-card-text>
        <p class="text-body-2 text-medium-emphasis mb-4">{{ t('dev.loginHint') }}</p>
        <v-text-field v-model="loginUsername" :label="t('dev.username')" variant="outlined" density="comfortable" autofocus @keydown.enter="login" />
        <v-text-field v-model="loginPassword" :label="t('dev.password')" type="password" variant="outlined" density="comfortable" @keydown.enter="login" />
        <v-btn block color="primary" size="large" :loading="loggingIn" @click="login">{{ t('dev.signIn') }}</v-btn>
      </v-card-text>
    </v-card>
  </v-container>

  <v-container v-else fluid class="dev-root pa-2">
    <v-overlay :model-value="openingPlan || !!operationMessage || (busy && !settingsOverview)" persistent class="align-center justify-center dev-loading-overlay">
      <div class="dev-loading-card">
        <v-progress-circular indeterminate size="56" width="4" color="primary" />
        <div class="dev-loading-text">{{ operationMessage || (openingPlan ? t('dev.loadingPlan') : t('dev.loading')) }}</div>
      </div>
    </v-overlay>
    <v-alert
      v-if="authoringEngine && authoringEngine !== 'opentap'"
      type="info"
      variant="tonal"
      class="mb-2"
    >
      {{ t('dev.unsupportedEngine', { engine: authoringEngine }) }}
    </v-alert>
    <PageHeader
      :state="debugState"
      :backend="sessionId ? 'connected' : 'disconnected'"
      show-logout
      settings-source="authoring"
      :settings-disabled="busy || isDebugActive || !!plan"
      @logout="logout"
    />
    <v-card class="dev-toolbar mb-2" rounded="0">
      <div class="toolbar-row">
        <v-tabs v-model="tab" density="compact" color="primary" class="dev-tabs">
          <v-tab value="plan" prepend-icon="mdi-file-tree">{{ t('dev.tapPlanEditor') }}</v-tab>
          <v-tab value="debug" prepend-icon="mdi-bug-play">{{ t('dev.debugTab') }}</v-tab>
        </v-tabs>
        <v-spacer />
      </div>
      <div class="toolbar-row mt-1">
        <v-select v-model="selectedPlanFile" :items="planFiles" item-title="fileName" item-value="fileName" :label="t('dev.tapPlan')" density="compact" variant="outlined" hide-details class="plan-select" :disabled="isDebugActive || !!plan" />
        <v-btn size="small" variant="tonal" prepend-icon="mdi-folder-open" :disabled="!selectedPlanFile || busy || isDebugActive || !!plan" @click="openSelectedPlan">{{ t('dev.open') }}</v-btn>
        <v-btn size="small" variant="tonal" prepend-icon="mdi-close-box-outline" :disabled="!plan || busy || isDebugActive" @click="closePlan">{{ t('dev.closePlan') }}</v-btn>
        <v-btn v-if="tab === 'plan'" size="small" variant="tonal" prepend-icon="mdi-file-plus" :disabled="busy || !!plan" @click="openNewPlanDialog">{{ t('dev.new') }}</v-btn>
        <v-btn v-if="tab === 'plan'" size="small" color="primary" variant="flat" prepend-icon="mdi-content-save" :disabled="!plan || busy" @click="savePlan()">{{ t('dev.save') }}</v-btn>
        <v-btn v-if="tab === 'plan'" size="small" variant="tonal" prepend-icon="mdi-content-save-edit-outline" :disabled="!plan || busy" @click="openSaveAsDialog">{{ t('dev.saveAs') }}</v-btn>
        <v-btn v-if="tab === 'plan'" size="small" variant="tonal" prepend-icon="mdi-refresh" :disabled="busy || isDebugActive" @click="refreshAll">{{ t('dev.refresh') }}</v-btn>
        <v-divider vertical class="mx-2" />
        <v-select :model-value="profileName" :items="settingsOverview?.profiles ?? []" item-title="name" item-value="name" :label="t('dev.benchProfile')" density="compact" variant="outlined" hide-details class="profile-select" :disabled="busy || isDebugActive || !!plan" @update:model-value="selectProfile" />
        <v-btn v-if="tab === 'plan'" size="small" variant="tonal" prepend-icon="mdi-tune" :disabled="!bench || busy || !!plan" @click="openProfileEditor">{{ t('dev.benchDetails') }}</v-btn>
        <v-select v-if="tab === 'plan'" v-model="selectedComponentType" :items="settingsOverview?.components ?? []" item-title="displayName" item-value="typeName" :label="t('dev.componentSettings')" density="compact" variant="outlined" hide-details class="component-select" :disabled="busy || !!plan" />
        <v-btn v-if="tab === 'plan'" size="small" variant="tonal" prepend-icon="mdi-cog" :disabled="!selectedComponentType || busy || !!plan" @click="openComponentEditor">{{ t('dev.editComponent') }}</v-btn>
        <v-btn v-if="tab === 'plan'" size="small" variant="tonal" prepend-icon="mdi-plus" :disabled="busy || !!plan" @click="openAddComponentDialog">{{ t('dev.addComponent') }}</v-btn>
        <v-spacer />
        <v-chip v-if="plan" size="small" :color="dirty ? 'warning' : 'success'" variant="tonal">{{ dirty ? t('dev.unsavedPlan') : t('dev.saved') }}</v-chip>
      </div>
    </v-card>

    <v-alert
      v-if="planIssueBannerVisible"
      type="error"
      variant="tonal"
      closable
      close-icon="mdi-close"
      :close-label="t('dev.dismissResourceIssues')"
      class="mb-2 plan-issue-banner"
      data-testid="plan-issue-banner"
      @click:close="dismissPlanIssueBanner"
    >
      {{ t('dev.stepIssues', { count: planIssueCount }) }}
    </v-alert>

    <v-window v-model="tab" class="dev-window">
      <v-window-item value="plan">
        <v-row class="fill-height">
          <v-col cols="12" md="4">
            <v-card class="panel-card">
              <v-card-title class="panel-title">
                <span>{{ t('dev.testPlan') }}</span>
                <span class="text-caption">{{ plan?.name || t('dev.noPlan') }}</span>
              </v-card-title>
              <div class="plan-meta pa-2">
                <div class="text-caption mb-1">{{ plan?.fileName || '—' }}</div>
                <div class="d-flex ga-1">
                  <v-btn size="x-small" variant="tonal" prepend-icon="mdi-plus" :disabled="!plan || busy" @click="openAddStepDialog">{{ t('dev.step') }}</v-btn>
                  <v-btn size="x-small" variant="tonal" prepend-icon="mdi-content-copy" :disabled="!selectedStepId" @click="copyStep">{{ t('dev.copy') }}</v-btn>
                  <v-btn size="x-small" variant="tonal" prepend-icon="mdi-content-paste" :disabled="!selectedStepId || busy" @click="pasteStep">{{ t('dev.paste') }}</v-btn>
                  <v-btn size="x-small" color="error" variant="tonal" prepend-icon="mdi-delete" :disabled="!selectedStepId || busy" @click="removeStep">{{ t('dev.delete') }}</v-btn>
                  <v-btn size="x-small" variant="tonal" prepend-icon="mdi-link-variant" :disabled="!plan || busy || isDebugActive" @click="openParameterManager()">{{ t('dev.parametersGroup') }}</v-btn>
                  <v-btn size="x-small" variant="tonal" prepend-icon="mdi-transit-connection-variant" :disabled="!plan || busy || isDebugActive" @click="inputOutputPanelOpen = true">{{ t('dev.inputOutputOverview') }}</v-btn>
                </div>
                <div class="text-caption mt-1">{{ t('dev.shortcutHint') }}</div>
              </div>
              <v-divider />
              <v-list density="compact" nav class="step-list" @dragover.prevent @contextmenu.prevent="onPlanContextMenu">
                <v-virtual-scroll :items="flatSteps" :item-height="58" height="100%" class="step-virtual">
                  <template #default="{ item }">
                    <v-list-item
                      :key="item.node.stepId"
                      :data-step-id="item.node.stepId"
                      draggable="true"
                      :active="selectedStepId === item.node.stepId"
                      :class="{
                        'drop-before': dropTargetId === item.node.stepId && dropPosition === 'before',
                        'drop-after': dropTargetId === item.node.stepId && dropPosition === 'after',
                        'drop-child': dropTargetId === item.node.stepId && dropPosition === 'child'
                      }"
                      @click="selectStep(item.node.stepId)"
                      @dragstart="onDragStart($event, item.node)"
                      @dragend="onDragEnd"
                      @dragover.prevent="onDragOver($event, item.node)"
                      @dragleave="onDragLeave(item.node.stepId)"
                      @drop.prevent="onDrop(item.node)"
                    >
                      <template #prepend>
                        <div class="breakpoint-slot">
                          <v-btn icon size="x-small" variant="text" :color="breakpoints.includes(item.node.stepId) ? 'error' : 'default'" @click.stop="toggleBreakpoint(item.node.stepId)">
                            <v-icon size="15">{{ breakpoints.includes(item.node.stepId) ? 'mdi-circle' : 'mdi-circle-outline' }}</v-icon>
                          </v-btn>
                          <v-icon v-if="debugPointerStepId === item.node.stepId" size="12" class="step-pause-arrow">mdi-arrow-right-bold</v-icon>
                        </div>
                      </template>
                      <v-list-item-title :style="{ paddingLeft: `${12 + item.depth * 18}px` }" class="step-title">{{ item.node.name }}</v-list-item-title>
                      <v-list-item-subtitle :style="{ paddingLeft: `${12 + item.depth * 18}px` }">{{ item.node.displayName }} · {{ item.node.enabled ? 'enabled' : 'disabled' }}</v-list-item-subtitle>
                      <template #append>
                        <v-icon v-if="issueFor(item.node.stepId)" color="error" size="18" :title="issueFor(item.node.stepId)">mdi-alert-circle</v-icon>
                      </template>
                    </v-list-item>
                  </template>
                </v-virtual-scroll>
                <v-list-item v-if="flatSteps.length === 0" :title="t('dev.noSteps')" />
              </v-list>
            </v-card>
          </v-col>
          <v-col cols="12" md="8">
            <v-card class="panel-card">
              <v-card-title class="panel-title">
                <span>{{ t('dev.stepProperties') }}</span>
                <span class="text-caption">{{ selectedStep?.node.path || t('dev.selectStep') }}</span>
                <v-spacer />
                <v-btn size="x-small" variant="text" prepend-icon="mdi-pencil-multiple" :disabled="!plan || busy" @click="showMultiEdit = true">
                  {{ t('dev.multiEdit') }}
                </v-btn>
              </v-card-title>
              <v-card-text v-if="selectedStep" class="step-editor">
                <v-row dense align="center" class="step-name-row">
                  <v-col class="flex-grow-1"><v-text-field v-model="stepDraft.name" :label="t('dev.stepName')" variant="outlined" density="compact" hide-details /></v-col>
                  <v-col cols="auto" class="d-flex align-center"><v-switch v-model="stepDraft.enabled" :label="t('dev.enabled')" color="primary" hide-details density="compact" class="step-enable-switch" /></v-col>
                </v-row>
                <div class="text-caption mt-1 mb-2">{{ selectedStep.node.typeName }}</div>
                <AnnotationEditor
                  v-if="selectedStep.node.annotations?.length"
                  :annotations="selectedStep.node.annotations"
                  :disabled="busy"
                  :write-states="annotationFieldStates"
                  :resource-unresolved-names="selectedUnresolvedResourceNames"
                  @update:annotation="onAnnotationUpdate"
                  @resource-selected="onResourceSelected"
                  @parameter-action="onParameterAction"
                  @input-output-action="onInputOutputAction"
                />
                <ParameterEditor v-else :parameters="selectedStep.node.parameters" :model-value="stepDisplayParams" @update:parameter="onStepParameter" @resource-selected="onStepResourceSelected" />
                <div v-if="fallbackParameters.length" class="fallback-parameters mt-3">
                  <div class="text-caption mb-1">{{ t('dev.additionalParameters') }}</div>
                  <ParameterEditor :parameters="fallbackParameters" :model-value="stepDisplayParams" @update:parameter="onStepParameter" @resource-selected="onStepResourceSelected" />
                </div>
                <div v-if="selectedScopedParameters.length" class="scoped-parameters mt-3">
                  <div class="d-flex align-center mb-1">
                    <span class="text-caption font-weight-bold">{{ t('dev.parametersGroup') }}</span>
                    <v-spacer />
                    <v-btn size="x-small" variant="text" prepend-icon="mdi-tune" @click="openParameterManagerForStep">
                      {{ t('dev.parameterManager') }}
                    </v-btn>
                  </div>
                  <v-list density="compact" class="scoped-parameter-list">
                    <v-list-item
                      v-for="parameter in selectedScopedParameters"
                      :key="parameter.name"
                      @click="editScopedParameter(parameter)"
                    >
                      <v-list-item-title>{{ parameter.displayName }}</v-list-item-title>
                      <v-list-item-subtitle>{{ parameter.name }} · {{ parameter.value ?? '—' }}</v-list-item-subtitle>
                      <template #append>
                        <v-chip size="x-small" variant="tonal">{{ parameter.bindings.length }}</v-chip>
                      </template>
                    </v-list-item>
                  </v-list>
                </div>
                <div class="d-flex align-center ga-2 mt-2">
                  <v-btn color="primary" size="small" prepend-icon="mdi-check" :disabled="busy" @click="saveSelectedStep">{{ t('dev.applyStep') }}</v-btn>
                  <span class="text-caption">{{ stepDirty ? t('dev.stepDirty') : t('dev.stepInSync') }}</span>
                </div>
              </v-card-text>
              <v-card-text v-else class="text-medium-emphasis">{{ t('dev.selectStep') }}</v-card-text>
            </v-card>
          </v-col>
        </v-row>
      </v-window-item>

      <v-window-item value="debug">
        <v-row class="fill-height">
          <v-col cols="12" md="4">
            <v-card class="panel-card">
              <v-card-title class="panel-title"><span>{{ t('dev.debugPlan') }}</span><span class="text-caption">{{ profileName }}</span></v-card-title>
              <v-card-text class="pa-2">
                <div class="text-caption mb-1">{{ plan?.fileName || t('dev.noPlanSelected') }}</div>
                <div class="text-caption mb-2">{{ t('dev.rightClickHint') }}</div>
                <v-list density="compact" nav class="step-list" @contextmenu.prevent="onStepListContextMenu">
                  <v-virtual-scroll :items="flatSteps" :item-height="58" height="100%" class="step-virtual">
                    <template #default="{ item }">
                      <v-list-item :key="item.node.stepId" :data-step-id="item.node.stepId" :active="selectedStepId === item.node.stepId" @click="selectStep(item.node.stepId)">
                        <template #prepend>
                          <div class="breakpoint-slot">
                            <v-btn icon size="x-small" variant="text" :color="breakpoints.includes(item.node.stepId) ? 'error' : 'default'" @click.stop="toggleBreakpoint(item.node.stepId)">
                              <v-icon size="15">{{ breakpoints.includes(item.node.stepId) ? 'mdi-circle' : 'mdi-circle-outline' }}</v-icon>
                            </v-btn>
                            <v-icon v-if="debugPointerStepId === item.node.stepId" size="12" class="step-pause-arrow">mdi-arrow-right-bold</v-icon>
                          </div>
                        </template>
                        <v-list-item-title :style="{ paddingLeft: `${12 + item.depth * 18}px` }" class="step-title">{{ item.node.name }}</v-list-item-title>
                        <v-list-item-subtitle :style="{ paddingLeft: `${12 + item.depth * 18}px` }">{{ item.node.displayName }}</v-list-item-subtitle>
                        <template #append>
                          <v-icon v-if="issueFor(item.node.stepId)" color="error" size="18" :title="issueFor(item.node.stepId)">mdi-alert-circle</v-icon>
                        </template>
                      </v-list-item>
                    </template>
                  </v-virtual-scroll>
                </v-list>
              </v-card-text>
            </v-card>
          </v-col>
          <v-col cols="12" md="8">
            <v-card class="panel-card">
              <v-card-title class="panel-title"><span>{{ t('dev.debugOutput') }}</span><v-chip size="small" :color="debugChipColor" variant="tonal">{{ debugState }}</v-chip></v-card-title>
              <div class="debug-toolbar pa-2">
                <v-chip size="small" :color="debugChipColor" variant="flat">{{ debugState }}</v-chip>
                <span class="text-caption">{{ debugStepText }}</span>
                <v-spacer />
                <v-btn size="small" color="success" variant="flat" :prepend-icon="isDebugActive ? 'mdi-play-circle' : 'mdi-play'" :disabled="!canRun" @click="startDebug('run')">{{ isDebugActive ? t('dev.resume') : t('dev.run') }}</v-btn>
                <v-btn size="small" color="success" variant="tonal" prepend-icon="mdi-play-box-outline" :disabled="!canStartDebug || !selectedStepId" @click="startDebug('single')">{{ t('dev.runSelected') }}</v-btn>
                <v-btn size="small" color="warning" variant="tonal" prepend-icon="mdi-pause" :disabled="debugState !== 'running'" @click="pauseDebug">{{ t('dev.pause') }}</v-btn>
                <v-btn size="small" color="primary" variant="tonal" prepend-icon="mdi-skip-next" :disabled="debugState !== 'paused'" @click="stepDebug">{{ t('dev.stepAction') }}</v-btn>
                <v-btn size="small" color="info" variant="tonal" prepend-icon="mdi-directions-fork" :disabled="debugState !== 'paused' || !selectedStepId" @click="jumpDebug">{{ t('dev.jump') }}</v-btn>
                <v-btn size="small" color="error" variant="tonal" prepend-icon="mdi-stop" :disabled="!isDebugActive" @click="abortDebug">{{ t('dev.abort') }}</v-btn>
              </div>
              <v-divider />
              <v-card-text class="pa-2 debug-body">
                <div class="debug-results">
                  <div class="text-caption mb-1">{{ t('dev.measurements') }}</div>
                  <v-table ref="debugResultsTable" density="compact" class="debug-table">
                    <thead>
                      <tr>
                        <th>{{ t('dev.step') }}</th>
                        <th v-for="column in debugResultColumns" :key="column.key" :class="{ 'numeric-col': columnTextAlign(column) === 'right' }" :data-column-key="column.key">{{ column.title }}</th>
                        <th>{{ t('execution.duration') }}</th>
                      </tr>
                    </thead>
                    <tbody>
                      <tr v-for="row in debugResultRows" :key="row.key" :class="`${row.verdict.toLowerCase()}-row`">
                        <td v-if="row.isFirst" :rowspan="row.rowSpan" class="debug-step-cell" :style="{ paddingLeft: `${12 + row.depth * 18}px` }"><strong>{{ row.stepName }}</strong></td>
                        <td v-for="column in debugResultColumns" :key="column.key" :class="{ 'numeric-cell': columnTextAlign(column) === 'right' }" :data-column-key="column.key">
                          <template v-if="isVerdictColumn(column)">
                            <v-chip v-if="debugResultCellVerdict(row, column) !== 'NotSet'" size="x-small" :color="debugVerdictColor(debugResultCellVerdict(row, column))" variant="flat">
                              {{ debugVerdictText(debugResultCellVerdict(row, column)) }}
                            </v-chip>
                          </template>
                          <template v-else>{{ debugResultCellText(row, column) }}</template>
                        </td>
                        <td>{{ row.duration }}</td>
                      </tr>
                      <tr v-if="results.length === 0"><td :colspan="debugResultColumns.length + 2" class="empty-cell">{{ t('dev.noMeasurements') }}</td></tr>
                    </tbody>
                  </v-table>
                </div>
                <template v-if="settingsStore.settings.showLogs">
                  <div v-if="debugLogsExpanded" class="debug-splitter" title="Drag to resize results and log" @pointerdown="startDebugLogResize" />
                  <div class="debug-log-area" :style="{ height: debugLogsExpanded ? `${debugLogHeight}px` : 'auto' }">
                    <div class="d-flex align-center mb-1 debug-log-toolbar">
                      <div class="text-caption">{{ t('dev.log') }}</div>
                      <v-spacer />
                      <v-btn size="x-small" variant="text" @click="debugLogsExpanded = !debugLogsExpanded">
                        {{ t(debugLogsExpanded ? 'execution.collapseLog' : 'execution.expandLog') }}
                      </v-btn>
                    </div>
                    <div v-show="debugLogsExpanded" class="debug-log">
                      <VirtualLogList :items="logs" height="100%" />
                      <div v-if="logs.length === 0" class="empty-cell">{{ t('dev.noDebugOutput') }}</div>
                    </div>
                  </div>
                </template>
              </v-card-text>
            </v-card>
          </v-col>
        </v-row>
      </v-window-item>
    </v-window>

    <div
      v-if="contextMenu"
      class="context-menu"
      :style="{ left: `${contextX}px`, top: `${contextY}px` }"
      @pointerdown.stop
    >
      <v-card rounded="sm" elevation="8">
        <v-list v-if="contextMode === 'plan'" density="compact" @click="contextMenu = false">
          <v-list-item prepend-icon="mdi-content-copy" :title="t('dev.copy')" :disabled="!contextStep || busy" @click="copyContextStep()" />
          <v-list-item prepend-icon="mdi-content-cut" :title="t('dev.cut')" :disabled="!contextStep || busy" @click="cutContextStep()" />
          <v-list-item prepend-icon="mdi-content-paste" :title="t('dev.paste')" :disabled="!contextStep || busy" @click="pasteContextStep()" />
          <v-list-item prepend-icon="mdi-delete" :title="t('dev.delete')" :disabled="!contextStep || busy" base-color="error" @click="deleteContextStep()" />
        </v-list>
        <v-list v-else density="compact" @click="contextMenu = false">
          <v-list-item prepend-icon="mdi-circle" :title="contextStep && breakpoints.includes(contextStep.stepId) ? t('dev.clearBreakpoint') : t('dev.setBreakpoint')" @click="contextToggleBreakpoint" />
          <v-list-item prepend-icon="mdi-play" :title="t('dev.runThisStep')" :disabled="!contextStep" @click="contextRunStep" />
          <v-list-item prepend-icon="mdi-directions-fork" :title="t('dev.jumpHere')" :disabled="debugState !== 'paused' || !contextStep" @click="contextJump" />
          <v-list-item prepend-icon="mdi-broom" :title="t('dev.clearBreakpoints')" @click="clearBreakpoints()" />
        </v-list>
      </v-card>
    </div>

    <v-dialog v-model="planWarningsDialog" max-width="760">
      <v-card>
        <v-card-title>{{ t('dev.planWarningsTitle') }}</v-card-title>
        <v-card-text>
          <v-alert type="warning" variant="tonal" class="mb-3">{{ t('dev.planWarningsHint') }}</v-alert>
          <v-list density="compact" max-height="360" class="plan-warning-list">
            <v-list-item v-for="(warning, index) in planWarnings" :key="index">
              <v-list-item-title class="text-wrap">{{ warning }}</v-list-item-title>
            </v-list-item>
          </v-list>
        </v-card-text>
        <v-card-actions>
          <v-spacer />
          <v-btn color="primary" variant="tonal" @click="planWarningsDialog = false">{{ t('dev.close') }}</v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>

    <ComponentSettingsDialog v-model="componentDialog" source="authoring" :type-name="componentEditorType" @saved="onSharedComponentSaved" />
    <MultiAnnotationDialog
      v-if="plan"
      v-model="showMultiEdit"
      :session-id="sessionId"
      :steps="flatSteps.map((item) => item.node)"
      @updated="onMultiAnnotationsUpdated"
    />

    <v-dialog v-model="newPlanDialog" max-width="520">
      <v-card><v-card-title>{{ t('dev.newTapPlan') }}</v-card-title><v-card-text>
        <v-text-field v-model="newPlanFileName" :label="t('dev.fileName')" :hint="t('dev.fileNameHint')" persistent-hint variant="outlined" density="comfortable" class="mb-4" />
      </v-card-text><v-card-actions><v-spacer /><v-btn variant="text" @click="newPlanDialog = false">{{ t('dev.cancel') }}</v-btn><v-btn color="primary" :disabled="!newPlanFileName.trim()" @click="createPlan">{{ t('dev.create') }}</v-btn></v-card-actions></v-card>
    </v-dialog>

    <v-dialog v-model="saveAsDialog" max-width="520">
      <v-card><v-card-title>{{ t('dev.saveAsTapPlan') }}</v-card-title><v-card-text>
        <v-text-field v-model="saveAsFileName" :label="t('dev.fileName')" :hint="t('dev.saveAsFileNameHint')" persistent-hint variant="outlined" density="comfortable" class="mb-4" />
      </v-card-text><v-card-actions><v-spacer /><v-btn variant="text" @click="saveAsDialog = false">{{ t('dev.cancel') }}</v-btn><v-btn color="primary" :disabled="!saveAsFileName.trim() || busy" @click="savePlanAs">{{ t('dev.saveAs') }}</v-btn></v-card-actions></v-card>
    </v-dialog>

    <v-dialog v-model="addStepDialog" max-width="780">
      <v-card><v-card-title>{{ t('dev.addTestStep') }}</v-card-title><v-card-text>
        <v-text-field v-model="stepSearch" :label="t('dev.searchSteps')" prepend-inner-icon="mdi-magnify" variant="outlined" density="compact" hide-details class="mb-3" />
        <v-switch
          v-if="selectedStep?.node.canAcceptChildren"
          v-model="addAsChild"
          :label="t('dev.addAsChild', { name: selectedStep.node.name })"
          color="primary"
          density="compact"
          hide-details
          class="mb-2"
        />
        <v-list max-height="390" class="type-list" density="compact">
          <v-list-group v-for="section in groupedStepTypes" :key="section.group" :value="section.group">
            <template #activator="{ props }">
              <v-list-item v-bind="props" :title="section.group" />
            </template>
            <v-list-item v-for="type in section.items" :key="type.typeName" :active="pendingStepType?.typeName === type.typeName" @click="pendingStepType = type">
              <v-list-item-title>{{ type.displayName }}</v-list-item-title>
              <v-list-item-subtitle>{{ type.typeName }} · {{ type.parameters.length }} parameters</v-list-item-subtitle>
            </v-list-item>
          </v-list-group>
          <v-list-item v-if="groupedStepTypes.length === 0" :title="t('dev.noMatchingSteps')" />
        </v-list>
        <v-text-field v-model="newStepName" :label="t('dev.stepNameOptional')" variant="outlined" density="compact" hide-details class="mt-3" />
      </v-card-text><v-card-actions><v-spacer /><v-btn variant="text" @click="addStepDialog = false">{{ t('dev.cancel') }}</v-btn><v-btn :color="stepAddedPulse ? 'success' : 'primary'" :prepend-icon="stepAddedPulse ? 'mdi-check' : undefined" :loading="addingStep" :disabled="busy" class="add-step-button" @click="addStep">{{ t('dev.add') }}</v-btn></v-card-actions></v-card>
    </v-dialog>

    <v-dialog v-model="profileDialog" max-width="1280" scrollable>
      <v-card>
        <v-card-title>{{ t('dev.benchProfiles') }}</v-card-title>
        <v-card-text>
          <v-alert v-if="profileDraft?.diagnostics?.length" type="warning" variant="tonal" class="mb-2">
            <div class="font-weight-bold mb-1">{{ t('dev.xmlDllMismatch') }}</div>
            <div v-for="message in profileDraft.diagnostics" :key="message">{{ message }}</div>
          </v-alert>
          <div class="bench-three-pane">
            <div class="bench-file-list">
              <div class="resource-heading pa-2">
                <span>{{ t('dev.profiles') }}</span>
                <v-btn size="x-small" variant="text" prepend-icon="mdi-plus" @click="openNewProfileDialog">{{ t('dev.add') }}</v-btn>
                <v-btn size="x-small" variant="text" color="error" :disabled="!profileEditName" @click="deleteEditingProfile">{{ t('dev.delete') }}</v-btn>
              </div>
              <v-list density="compact" nav>
                <v-list-item
                  v-for="profile in settingsOverview?.profiles ?? []"
                  :key="profile.name"
                  :active="profileEditName === profile.name"
                  :title="profile.name"
                  :subtitle="`${profile.instrumentCount} inst · ${profile.dutCount} DUT · ${profile.connectionCount} conn${profile.isCurrent ? ' · current' : ''}`"
                  @click="selectBenchProfileForEdit(profile.name)"
                />
              </v-list>
            </div>
            <div class="bench-resource-pane">
              <v-select
                v-model="selectedProfileKind"
                :items="profileBucketOptions"
                item-title="title"
                item-value="kind"
                :label="t('dev.settingsFile')"
                density="compact"
                variant="outlined"
                hide-details
                class="mb-2"
              />
              <v-list density="compact" nav>
                <v-list-item
                  v-for="resource in selectedBucketResources"
                  :key="resource.name"
                  :active="selectedProfileResourceName === resource.name"
                  @click="selectProfileResource(resource.name)"
                >
                  <v-list-item-title>{{ resource.name }}</v-list-item-title>
                  <v-list-item-subtitle>{{ resource.typeName }}</v-list-item-subtitle>
                </v-list-item>
                <v-list-item v-if="selectedBucketResources.length === 0">
                  <v-list-item-subtitle>{{ t('dev.noResources', { name: selectedBucketTitle }) }}</v-list-item-subtitle>
                </v-list-item>
              </v-list>
              <div class="d-flex ga-2 pa-2">
                <v-btn size="small" variant="tonal" prepend-icon="mdi-plus" @click="openAddProfileResource(selectedProfileKind)">{{ t('dev.addResource') }}</v-btn>
                <v-btn size="small" variant="text" color="error" :disabled="!selectedProfileResource" @click="removeSelectedProfileResource">{{ t('dev.deleteResource') }}</v-btn>
              </div>
            </div>
            <div class="bench-parameter-pane">
              <template v-if="selectedProfileResource">
                <div class="resource-heading"><span>{{ selectedProfileResource.name }}</span></div>
                <v-text-field :model-value="selectedProfileResource.name" :label="t('dev.name')" variant="outlined" density="compact" class="mb-2" @update:model-value="renameSelectedProfileResource" />
                <ParameterEditor
                  :parameters="selectedProfileResource.parameters"
                  :model-value="profileResourceValues"
                  @update:parameter="onProfileResourceParameter"
                />
              </template>
              <div v-else class="text-caption pa-4">{{ t('dev.selectResource') }}</div>
            </div>
          </div>
        </v-card-text>
        <v-card-actions>
          <v-btn variant="text" @click="profileDialog = false">{{ t('dev.close') }}</v-btn>
          <v-spacer />
          <v-btn color="primary" :disabled="!profileDraft || busy" @click="saveProfile">{{ t('dev.saveProfile') }}</v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>


    <v-dialog v-model="newProfileDialog" max-width="520">
      <v-card>
        <v-card-title>{{ t('dev.newBenchProfile') }}</v-card-title>
        <v-card-text>
          <v-text-field v-model="newProfileName" :label="t('dev.profileName')" variant="outlined" density="compact" autofocus @keydown.enter="createNewProfile" />
        </v-card-text>
        <v-card-actions>
          <v-spacer />
          <v-btn variant="text" @click="newProfileDialog = false">{{ t('dev.cancel') }}</v-btn>
          <v-btn color="primary" :disabled="!newProfileName.trim()" @click="createNewProfile">{{ t('dev.create') }}</v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>

    <v-dialog v-model="addProfileResourceDialog" max-width="720">
      <v-card><v-card-title>Add {{ profileResourceKind }}</v-card-title><v-card-text>
        <v-text-field v-model="resourceSearch" :label="t('dev.searchSteps')" prepend-inner-icon="mdi-magnify" variant="outlined" density="compact" hide-details class="mb-3" />
        <v-list max-height="400" class="type-list" density="compact">
          <v-list-group v-for="section in groupedResourceTypes" :key="section.group" :value="section.group">
            <template #activator="{ props }">
              <v-list-item v-bind="props" :title="section.group" />
            </template>
            <v-list-item v-for="type in section.items" :key="type.typeName" :active="pendingResourceType?.typeName === type.typeName" @click="chooseProfileResourceType(type)">
              <v-list-item-title>{{ type.displayName }}</v-list-item-title><v-list-item-subtitle>{{ type.typeName }}</v-list-item-subtitle>
            </v-list-item>
          </v-list-group>
          <v-list-item v-if="groupedResourceTypes.length === 0" :title="t('dev.noMatchingPlugins')" />
        </v-list>
      </v-card-text><v-card-actions><v-spacer /><v-btn variant="text" @click="addProfileResourceDialog = false">{{ t('dev.cancel') }}</v-btn><v-btn color="primary" :disabled="!pendingResourceType" @click="addProfileResource">{{ t('dev.add') }}</v-btn></v-card-actions></v-card>
    </v-dialog>

    <v-dialog v-model="addComponentDialog" max-width="720" scrollable>
      <v-card><v-card-title>{{ t('dev.addComponentTitle') }}</v-card-title><v-card-text>
        <p class="text-body-2 text-medium-emphasis">{{ t('dev.addComponentHint') }}</p>
        <v-list v-if="availableComponents.length" class="type-list" density="compact">
          <v-list-item
            v-for="component in availableComponents"
            :key="component.typeName"
            :active="selectedAvailableComponent === component.typeName"
            @click="selectedAvailableComponent = component.typeName"
          >
            <v-list-item-title>{{ component.displayName }}</v-list-item-title>
            <v-list-item-subtitle>{{ component.groupName ? component.groupName + ' · ' : '' }}{{ component.typeName }}</v-list-item-subtitle>
            <template #append>
              <v-chip v-if="component.isList" size="x-small" variant="tonal">{{ t('dev.componentList') }}</v-chip>
            </template>
          </v-list-item>
        </v-list>
        <v-alert v-else type="info" variant="tonal">{{ t('dev.noAvailableComponents') }}</v-alert>
      </v-card-text><v-card-actions><v-btn variant="text" @click="addComponentDialog = false">{{ t('dev.cancel') }}</v-btn><v-spacer /><v-btn color="primary" :disabled="!selectedAvailableComponent || busy" @click="addComponent">{{ t('dev.add') }}</v-btn></v-card-actions></v-card>
    </v-dialog>

    <ParameterCreateDialog
      v-if="parameterCreateRequest"
      v-model="parameterCreateOpen"
      :session-id="sessionId"
      :request="parameterCreateRequest"
      :scope-options="parameterScopeOptions"
      @changed="onParameterChanged"
    />
    <ParameterManagerDialog
      v-model="parameterManagerOpen"
      :session-id="sessionId"
      :parameters="plan?.parameters ?? []"
      :scope-filter-step-id="parameterManagerFilterStepId"
      :focus-parameter-name="parameterManagerFocusName"
      :focus-scope-step-id="parameterManagerFocusScopeStepId"
      @changed="onParameterChanged"
      @locate="onParameterLocate"
    />
    <OutputPickerDialog
      v-model="outputPickerOpen"
      :outputs="outputPickerOutputs"
      :input-label="outputPickerInputLabel"
      :error="outputPickerError"
      :loading="outputPickerLoading"
      @selected="onOutputSelected"
    />
    <InputOutputPanel
      v-model="inputOutputPanelOpen"
      :links="plan?.inputOutputLinks ?? []"
      :references="plan?.inputReferences ?? []"
      @locate="onInputOutputLocate"
    />
  </v-container>
</template>

<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import ParameterEditor from '@/components/ParameterEditor.vue';
import AnnotationEditor from '@/components/AnnotationEditor.vue';
import MultiAnnotationDialog from '@/components/MultiAnnotationDialog.vue';
import ParameterCreateDialog from '@/components/ParameterCreateDialog.vue';
import ParameterManagerDialog from '@/components/ParameterManagerDialog.vue';
import OutputPickerDialog from '@/components/OutputPickerDialog.vue';
import InputOutputPanel from '@/components/InputOutputPanel.vue';
import PageHeader from '@/components/PageHeader.vue';
import ComponentSettingsDialog from '@/components/ComponentSettingsDialog.vue';
import VirtualLogList from '@/components/VirtualLogList.vue';
import { appConfig } from '@/config';
import { notify } from '@/notifications';
import { authoringApi, AuthoringApiError, getAuthoringToken, setAuthoringToken } from '@/services/authoringApi';
import { useSettingsStore } from '@/stores/settings';
import { AnnotationWriteTracker, SerialTaskQueue } from '@/utils/annotationWrites';
import { canSwitchBenchProfile, switchBenchProfile } from '@/utils/benchProfileSwitch';
import { DEBUG_TERMINAL_STATES, DebugEventPoller } from '@/utils/debugEventPoller';
import { resolveDebugStepPointerId } from '@/utils/debugStepPointer';
import { buildApplyStepParameters, hasResourceSelection, isResourceParameterType, unresolvedResourceNames } from '@/utils/stepApply';
import { findAnnotationByPath, markAnnotationChoice } from '@/utils/annotationTree';
import { buildPlanIssueBannerSignature, isPlanIssueBannerVisible } from '@/utils/planIssueBanner';
import { isPlanSaved, type PlanSaveResult } from '@/utils/planSave';
import { updateSettingParameter } from '@/utils/settingParameters';
import { resourceFromType } from '@/utils/componentSettings';
import {
  columnTextAlign,
  isVerdictColumn,
  legacyRowCell,
  parseExecutionVerdict,
  parseResultEventPayload,
  resultCellText,
  selectMainResultSchema
} from '@/utils/executionResultPresentation';
import type {
  AuthoringAnnotationNode,
  AuthoringAnnotationFieldState,
  AuthoringAnnotationUpdate,
  AuthoringDebugStatus,
  AuthoringEvent,
  AuthoringParameterBinding,
  AuthoringParameterInfo,
  AuthoringAvailableOutput,
  AuthoringPlanDocument,
  AuthoringPlanFile,
  AuthoringPluginDescriptor,
  AuthoringSessionResponse,
  AuthoringStepNode
} from '@/types/authoring';
import type {
  BenchProfileDto,
  ComponentSettingSummaryDto,
  SettingPluginTypeDto,
  SettingResourceDto,
  SettingsOverviewDto
} from '@/types/settings';
import type { ResultCell, ResultDisplayColumn, ResultTableSnapshot } from '@/types/execution';

interface FlatStep { node: AuthoringStepNode; depth: number }
interface ParameterCreateRequest {
  stepId: string;
  stepPath: string;
  member: string;
  memberDisplayName: string;
  suggestedName: string;
  defaultScopeStepId: string | null;
}
type ParameterAction = 'parameterize' | 'parameterize-testplan' | 'edit-parameter' | 'unparameterize';
type InputOutputAction = 'assign-output' | 'unassign-output' | 'bind-input-reference' | 'unbind-input-reference';
interface DebugResult { stepId: string; stepRunId: string; stepName: string; resultName: string; value: string; low: string; high: string; unit: string; verdict: string; tableId?: string; cells?: Record<string, ResultCell> }
interface DebugResultRow extends DebugResult { key: string; depth: number; isFirst: boolean; rowSpan: number; duration: string }
interface DebugLog { time: string; level: string; message: string }
interface ProfileDraft extends BenchProfileDto { instruments: SettingResourceDto[]; duts: SettingResourceDto[]; connections: SettingResourceDto[] }

const { t } = useI18n();
const settingsStore = useSettingsStore();
const tokenPresent = ref(!!getAuthoringToken());
const loginUsername = ref('admin');
const loginPassword = ref('');
const loginError = ref('');
const loggingIn = ref(false);
const busy = ref(false);
const error = ref('');
const annotationPending = ref(0);
const operationMessage = ref('');
const statusMessage = ref('');
const planWarningsDialog = ref(false);
const planWarnings = ref<string[]>([]);
const tab = ref<'plan' | 'debug'>('plan');
const parameterCreateOpen = ref(false);
const parameterCreateRequest = ref<ParameterCreateRequest | null>(null);
const parameterManagerOpen = ref(false);
const parameterManagerFilterStepId = ref<string | null | undefined>(undefined);
const parameterManagerFocusName = ref<string | null>(null);
const parameterManagerFocusScopeStepId = ref<string | null | undefined>(undefined);
const outputPickerOpen = ref(false);
const outputPickerNode = ref<AuthoringAnnotationNode | null>(null);
const outputPickerOutputs = ref<AuthoringAvailableOutput[]>([]);
const outputPickerLoading = ref(false);
const outputPickerError = ref('');
const inputOutputPanelOpen = ref(false);

watch(statusMessage, (message) => { if (message) notify('info', message); });
watch(error, (message) => { if (message) notify('error', message); });
watch(loginError, (message) => { if (message) notify('error', message); });

const sessionId = ref('');
const authoringEngine = ref('opentap');
const stepTypes = ref<AuthoringPluginDescriptor[]>([]);
const stepTypesLoaded = ref(false);
const plans = ref<AuthoringPlanFile[]>([]);
const planFiles = computed(() => plans.value);
const selectedPlanFile = ref('');
const plan = ref<AuthoringPlanDocument | null>(null);
const selectedStepId = ref('');
const annotationWrites = new AnnotationWriteTracker();
const annotationQueue = new SerialTaskQueue();
const annotationWriteVersion = ref(0);
let annotationBlockingWrites = 0;
const annotationFieldStates = computed<Record<string, AuthoringAnnotationFieldState>>(() => {
  annotationWriteVersion.value;
  return annotationWrites.statesFor(selectedStepId.value);
});
const stepDraft = reactive({ name: '', enabled: true, params: {} as Record<string, string> });
const userSelectedResources = ref<Set<string>>(new Set());
const stepDirty = ref(false);
const dirty = ref(false);
const draggedStepId = ref('');
const dropTargetId = ref('');
const dropPosition = ref<'before' | 'after' | 'child'>('after');
let dragGhost: HTMLElement | null = null;
let nativeDragGhost: HTMLElement | null = null;

const settingsOverview = ref<SettingsOverviewDto | null>(null);
const profileName = ref('');
const bench = ref<BenchProfileDto | null>(null);
const profileDraft = ref<ProfileDraft | null>(null);
const profileDialog = ref(false);
const profileResourceKind = ref<'instrument' | 'dut' | 'connection'>('instrument');
const selectedProfileKind = ref<'instrument' | 'dut' | 'connection'>('instrument');
const selectedProfileResourceName = ref('');
const profileEditName = ref('');
const newProfileDialog = ref(false);
const newProfileName = ref('');
const addProfileResourceDialog = ref(false);
const pendingResourceType = ref<SettingPluginTypeDto | null>(null);
const resourceSearch = ref('');
const selectedComponentType = ref('');
const componentDialog = ref(false);
const componentEditorType = ref('');
const addComponentDialog = ref(false);
const availableComponents = ref<ComponentSettingSummaryDto[]>([]);
const selectedAvailableComponent = ref('');
const resourceTypes = reactive<Record<'instrument' | 'dut' | 'connection' | 'resultListener', SettingPluginTypeDto[]>>({
  instrument: [], dut: [], connection: [], resultListener: []
});

const newPlanDialog = ref(false);
const newPlanFileName = ref('');
const saveAsDialog = ref(false);
const saveAsFileName = ref('');
const openingPlan = ref(false);
const addStepDialog = ref(false);
const stepSearch = ref('');
const pendingStepType = ref<AuthoringPluginDescriptor | null>(null);
const newStepName = ref('');
const addAsChild = ref(false);
const addingStep = ref(false);
const stepAddedPulse = ref(false);
let stepAddedPulseTimer: ReturnType<typeof setTimeout> | null = null;

const breakpoints = ref<string[]>([]);
const debugState = ref('idle');
const showMultiEdit = ref(false);
const debugLogsExpanded = ref(true);
const currentStepId = ref<string | null>(null);
const pausedAtStepId = ref<string | null>(null);
const results = ref<DebugResult[]>([]);
const debugResultTables = ref<ResultTableSnapshot[]>([]);
const debugStepDurations = ref<Record<string, string>>({});
const debugResultsTable = ref<{ $el?: HTMLElement } | null>(null);
const debugFallbackColumns = computed<ResultDisplayColumn[]>(() => [
  { key: 'resultName', title: t('execution.resultName'), valueKind: 'Text', role: 'Name' },
  { key: 'result', title: t('execution.result'), valueKind: 'Text', role: 'Value' },
  { key: 'low', title: t('execution.low'), valueKind: 'Number', role: 'LowerLimit' },
  { key: 'high', title: t('execution.high'), valueKind: 'Number', role: 'UpperLimit' },
  { key: 'unit', title: t('execution.unit'), valueKind: 'Text', role: 'Unit' },
  { key: 'verdict', title: t('execution.verdict'), valueKind: 'Text', role: 'Verdict' }
]);
const debugMainSchema = computed(() => selectMainResultSchema(debugResultTables.value));
/**
 * Debug uses the same heading source as Execution: the first published v2
 * Measurement table, otherwise the Runner's effective default columns, and
 * only then the localized legacy fallback (for older runners).
 */
const debugResultColumns = computed<ResultDisplayColumn[]>(() =>
  debugMainSchema.value.columns.length > 0
    ? debugMainSchema.value.columns
    : (settingsOverview.value?.resultDisplay?.columns.length ?? 0) > 0
      ? settingsOverview.value!.resultDisplay!.columns
      : debugFallbackColumns.value
);
const debugResultRows = computed<DebugResultRow[]>(() => {
  // Group only contiguous results from the same Step. A debug jump can run an
  // earlier Step again; those new results must be appended at the bottom instead
  // of being merged into the original group higher in the table.
  const groups: { key: string; rows: DebugResult[] }[] = [];
  for (const result of results.value) {
    const groupKey = `${result.stepId || result.stepName || '—'}|${result.stepRunId || ''}`;
    const last = groups[groups.length - 1];
    if (!last || last.key !== groupKey) groups.push({ key: groupKey, rows: [result] });
    else last.rows.push(result);
  }
  return groups.flatMap((group, groupIndex) =>
    group.rows.map((row, index) => ({
      ...row,
      key: `${groupIndex}:${group.key}:${index}:${row.resultName}`,
      depth: flatSteps.value.find((item) => item.node.stepId === row.stepId)?.depth ?? 0,
      stepName: row.stepName || '—',
      isFirst: index === 0,
      rowSpan: group.rows.length,
      duration: index === 0 ? debugStepDurations.value[row.stepId] ?? '' : ''
    }))
  );
});
function debugResultCell(row: DebugResult, column: ResultDisplayColumn): ResultCell {
  if (row.cells && Object.prototype.hasOwnProperty.call(row.cells, column.key)) {
    return row.cells[column.key] ?? { kind: 'Null' };
  }
  return legacyRowCell({
    resultName: row.resultName,
    result: row.value,
    low: row.low,
    high: row.high,
    unit: row.unit,
    verdict: parseExecutionVerdict(row.verdict)
  }, column, row.verdict);
}
function debugResultCellText(row: DebugResult, column: ResultDisplayColumn) {
  const text = resultCellText(debugResultCell(row, column), '—');
  if (isVerdictColumn(column) && parseExecutionVerdict(text) === 'NotSet' && row.verdict && row.verdict !== 'NotSet') return row.verdict;
  return text;
}
function debugResultCellVerdict(row: DebugResult, column: ResultDisplayColumn) {
  return parseExecutionVerdict(debugResultCellText(row, column));
}
function debugVerdictText(verdict: ReturnType<typeof parseExecutionVerdict>) {
  switch (verdict) {
    case 'Pass': return t('execution.pass');
    case 'Fail': return t('execution.fail');
    case 'Abort': return t('execution.abort');
    case 'Inconclusive': return t('execution.inconclusive');
    default: return t('execution.notSet');
  }
}
function debugVerdictColor(verdict: ReturnType<typeof parseExecutionVerdict>) {
  if (verdict === 'Pass') return 'success';
  if (verdict === 'Fail') return 'error';
  if (verdict === 'Abort') return 'warning';
  if (verdict === 'Inconclusive') return 'secondary';
  return 'default';
}
watch(() => debugResultRows.value.length, async () => {
  await nextTick();
  const root = (debugResultsTable.value as { $el?: HTMLElement } | null)?.$el;
  const wrapper = root?.querySelector('.v-table__wrapper') as HTMLElement | null;
  if (wrapper) wrapper.scrollTop = wrapper.scrollHeight;
});
const logs = ref<DebugLog[]>([]);
const debugLogHeight = ref(200);
let debugResizeStartY = 0;
let debugResizeStartHeight = 200;
const pendingDebugLogs: DebugLog[] = [];
let debugLogTimer: ReturnType<typeof setTimeout> | null = null;
const contextMenu = ref(false);
const contextMode = ref<'plan' | 'debug'>('debug');
const contextX = ref(0);
const contextY = ref(0);
const contextStep = ref<AuthoringStepNode | null>(null);

const flatSteps = computed<FlatStep[]>(() => flatten(plan.value?.steps ?? []));
const selectedStep = computed(() => flatSteps.value.find((item) => item.node.stepId === selectedStepId.value) ?? null);
const fallbackParameters = computed(() => {
  const node = selectedStep.value?.node;
  if (!node?.annotations?.length) return [];
  const annotationNames = new Set(node.annotations.map((annotation) => annotation.name));
  return node.parameters.filter((parameter) =>
    !annotationNames.has(parameter.name) && parameter.name !== 'Name' && parameter.name !== 'Enabled');
});
const outputPickerInputLabel = computed(() => {
  const node = outputPickerNode.value;
  if (!node) return '';
  const step = selectedStep.value?.node;
  return `${step?.path ?? ''} / ${node.displayName}`;
});

const selectedScopedParameters = computed<AuthoringParameterInfo[]>(() => {
  if (!selectedStepId.value) return [];
  return (plan.value?.parameters ?? []).filter((parameter) => parameter.scopeStepId === selectedStepId.value);
});
const parameterScopeOptions = computed(() => {
  const options: { title: string; value: string | null }[] = [{ title: t('dev.testPlan'), value: null }];
  const sourceId = parameterCreateRequest.value?.stepId;
  if (!sourceId) return options;
  const byId = new Map(flatSteps.value.map((item) => [item.node.stepId, item.node]));
  let parentId = byId.get(sourceId)?.parentStepId;
  const ancestors: { title: string; value: string }[] = [];
  while (parentId) {
    const parent = byId.get(parentId);
    if (!parent) break;
    ancestors.push({ title: parent.path || parent.name, value: parent.stepId });
    parentId = parent.parentStepId;
  }
  return [...options, ...ancestors.reverse()];
});
const planIssues = computed(() => (plan.value?.issues ?? []).reduce<Record<string, string>>((result, issue) => {
  if (!result[issue.stepId]) result[issue.stepId] = issue.message;
  return result;
}, {}));
const planIssueCount = computed(() => Object.keys(planIssues.value).length);
const dismissedPlanIssueSignature = ref('');
const planIssueSignature = computed(() => buildPlanIssueBannerSignature(plan.value?.fileName, plan.value?.issues ?? []));
const planIssueBannerVisible = computed(() => isPlanIssueBannerVisible(planIssueSignature.value, dismissedPlanIssueSignature.value));
// A dismissal belongs to the exact alert the user saw. A new affected plan or
// changed issue set is a new alert; reopening the same plan shows it again.
watch(planIssueSignature, () => {
  dismissedPlanIssueSignature.value = '';
});
function dismissPlanIssueBanner() {
  dismissedPlanIssueSignature.value = planIssueSignature.value;
}
function issueFor(stepId: string) {
  return planIssues.value[stepId] ?? '';
}
const currentStepName = computed(() => flatSteps.value.find((item) => item.node.stepId === currentStepId.value)?.node.name ?? '—');
const pausedStepName = computed(() => flatSteps.value.find((item) => item.node.stepId === pausedAtStepId.value)?.node.name ?? '—');
const isDebugActive = computed(() => ['starting', 'running', 'paused'].includes(debugState.value));
const debugPointerStepId = computed(() => resolveDebugStepPointerId({
  state: debugState.value,
  currentStepId: currentStepId.value,
  pausedAtStepId: pausedAtStepId.value
}));
const canStartDebug = computed(() => !!sessionId.value && !!plan.value && !busy.value && !isDebugActive.value);
// Run is also the continue action while paused: resume to the next breakpoint
// rather than trying to start a second debug run from the current step.
const canRun = computed(() => canStartDebug.value || (!!sessionId.value && !!plan.value && !busy.value && debugState.value === 'paused'));
const debugChipColor = computed(() => debugState.value === 'paused' ? 'warning' : debugState.value === 'running' || debugState.value === 'starting' ? 'primary' : debugState.value === 'completed' ? 'success' : (DEBUG_TERMINAL_STATES as readonly string[]).includes(debugState.value) ? 'error' : 'default');
const debugStepText = computed(() => pausedAtStepId.value
  ? t('dev.pausedAt', { name: pausedStepName.value })
  : (DEBUG_TERMINAL_STATES as readonly string[]).includes(debugState.value)
    ? (currentStepId.value ? t('dev.lastStep', { name: currentStepName.value }) : t('dev.runFinished'))
    : currentStepId.value ? t('dev.runningStep', { name: currentStepName.value }) : t('dev.noActiveDebug'));
const filteredStepTypes = computed(() => {
  const query = stepSearch.value.trim().toLowerCase();
  return stepTypes.value.filter((type) => !query || type.displayName.toLowerCase().includes(query) || type.typeName.toLowerCase().includes(query));
});
const groupedStepTypes = computed(() => groupTypes(filteredStepTypes.value));
const profileBuckets = computed(() => profileDraft.value ? [
  { kind: 'instrument' as const, title: 'Instruments', items: profileDraft.value.instruments },
  { kind: 'dut' as const, title: 'DUTs', items: profileDraft.value.duts },
  { kind: 'connection' as const, title: 'Connections', items: profileDraft.value.connections }
] : []);
const profileBucketOptions = computed(() => profileBuckets.value.map((bucket) => ({ title: bucket.title, kind: bucket.kind })));
const selectedBucketResources = computed(() => profileBuckets.value.find((bucket) => bucket.kind === selectedProfileKind.value)?.items ?? []);
const selectedBucketTitle = computed(() => profileBuckets.value.find((bucket) => bucket.kind === selectedProfileKind.value)?.title ?? 'Resources');
const selectedProfileResource = computed(() => selectedBucketResources.value.find((resource) => resource.name === selectedProfileResourceName.value) ?? null);
const filteredResourceTypes = computed(() => resourceTypes[profileResourceKind.value].filter((type) => !resourceSearch.value.trim() || type.displayName.toLowerCase().includes(resourceSearch.value.trim().toLowerCase())));
const groupedResourceTypes = computed(() => groupTypes(filteredResourceTypes.value));
function groupTypes<T extends { groups: string[] }>(items: T[]) {
  const groups = new Map<string, T[]>();
  for (const item of items) {
    const key = item.groups.length ? item.groups.join(' / ') : 'General';
    const list = groups.get(key) ?? [];
    list.push(item);
    groups.set(key, list);
  }
  return [...groups.entries()]
    .sort(([left], [right]) => left.localeCompare(right))
    .map(([group, entries]) => ({ group, items: entries }));
}
const profileResourceValues = computed<Record<string, string>>(() => Object.fromEntries((selectedProfileResource.value?.parameters ?? []).map((p) => [p.name, p.value])));

onMounted(async () => {
  window.addEventListener('pagehide', onPageHide);
  window.addEventListener('keydown', onKeyDown);
  document.addEventListener('pointerdown', onContextOutside);
  document.addEventListener('dragover', positionDragGhost, true);
  if (tokenPresent.value) await bootstrap();
});
onBeforeUnmount(() => {
  window.removeEventListener('pagehide', onPageHide);
  window.removeEventListener('keydown', onKeyDown);
  document.removeEventListener('pointerdown', onContextOutside);
  document.removeEventListener('dragover', positionDragGhost, true);
  cleanupDragArtifacts();
  if (stepAddedPulseTimer) clearTimeout(stepAddedPulseTimer);
  if (debugLogTimer) clearTimeout(debugLogTimer);
  stopDebugLogResize();
  stopPolling();
  releaseSession();
});
function onContextOutside(event: PointerEvent) {
  if (!(event.target as Element | null)?.closest('.context-menu')) contextMenu.value = false;
}

function onPageHide() { releaseSession(); }
function releaseSession() {
  const id = sessionId.value;
  if (!id) return;
  sessionId.value = '';
  const token = getAuthoringToken();
  void fetch(`${appConfig.authoringApiBaseUrl.replace(/\/$/, '')}/api/v1/authoring/sessions/${id}`, { method: 'DELETE', keepalive: true, headers: token ? { Authorization: `Bearer ${token}` } : undefined }).catch(() => undefined);
}

async function bootstrap() {
  busy.value = true;
  error.value = '';
  resetDebugState();
  try {
    const session: AuthoringSessionResponse = await authoringApi.createSession();
    sessionId.value = session.sessionId;
    authoringEngine.value = session.engine ?? 'opentap';
    // Step types are only needed when the Add Step dialog opens; defer the expensive
    // plugin catalog request so the editor becomes usable faster.
    const [planList, overview] = await Promise.all([authoringApi.listPlans(), authoringApi.getSettingsOverview()]);
    stepTypes.value = [];
    stepTypesLoaded.value = false;
    plans.value = planList;
    applyOverview(overview);
    // Bind the session to the current Bench profile before the first plan open. Without this
    // the authoring runner has no profile and the first Open can fail.
    if (profileName.value) await authoringApi.selectSessionProfile(session.sessionId, profileName.value);
    await loadBench(profileName.value);
    if (!selectedPlanFile.value && plans.value.length) selectedPlanFile.value = plans.value[0].fileName;
  } catch (reason) { await handleError(reason); } finally { busy.value = false; }
}

function applyOverview(overview: SettingsOverviewDto) {
  settingsOverview.value = overview;
  profileName.value = overview.currentProfile || overview.profiles[0]?.name || '';
  if (!selectedComponentType.value) selectedComponentType.value = overview.components.find((c) => c.typeName === 'OpenTap.EngineSettings')?.typeName ?? overview.components[0]?.typeName ?? '';
}

async function login() {
  if (!loginUsername.value.trim() || !loginPassword.value) return;
  loggingIn.value = true; loginError.value = '';
  try {
    const result = await authoringApi.login(loginUsername.value.trim(), loginPassword.value);
    setAuthoringToken(result.token); tokenPresent.value = true; loginPassword.value = ''; await bootstrap();
  } catch (reason) { loginError.value = reason instanceof Error ? reason.message : String(reason); } finally { loggingIn.value = false; }
}

async function logout() {
  stopPolling();
  resetDebugState();
  if (sessionId.value) { const id = sessionId.value; sessionId.value = ''; await authoringApi.deleteSession(id).catch(() => undefined); }
  setAuthoringToken(''); tokenPresent.value = false; plan.value = null; bench.value = null; settingsOverview.value = null; stepTypes.value = []; stepTypesLoaded.value = false;
}

async function handleError(reason: unknown) {
  if (reason instanceof AuthoringApiError && reason.status === 401) { resetDebugState(); setAuthoringToken(''); tokenPresent.value = false; loginError.value = 'Login expired. Please sign in again.'; return; }
  error.value = reason instanceof Error ? reason.message : String(reason);
}

function flatten(nodes: AuthoringStepNode[]): FlatStep[] {
  const result: FlatStep[] = [];
  const walk = (items: AuthoringStepNode[], depth: number) => items.forEach((node) => { result.push({ node, depth }); walk(node.children, depth + 1); });
  walk(nodes, 0);
  return result;
}
function applyPlan(next: AuthoringPlanDocument) {
  plan.value = next;
  const flat = flatten(next.steps);
  annotationWrites.forgetSteps(new Set(flat.map((item) => item.node.stepId)));
  annotationWriteVersion.value++;
  if (!flat.some((item) => item.node.stepId === selectedStepId.value)) selectedStepId.value = flat[0]?.node.stepId ?? '';
  syncStepDraft();
  void ensureStepAnnotations(selectedStepId.value);
}

function onMultiAnnotationsUpdated(next: AuthoringPlanDocument) {
  applyPlan(next);
  dirty.value = true;
}

async function ensureStepAnnotations(stepId: string) {
  if (!stepId || !sessionId.value) return;
  const node = flatSteps.value.find((item) => item.node.stepId === stepId)?.node;
  // null means the backend deliberately omitted annotations during a lazy open.
  if (!node || node.annotations != null) return;
  try {
    const annotations = await authoringApi.getMultiAnnotations(sessionId.value, [stepId]);
    if (node.annotations == null) node.annotations = annotations;
  } catch (reason) {
    await handleError(reason);
  }
}

function applyAnnotationPatch(next: AuthoringPlanDocument, stepId: string) {
  const current = flatSteps.value.find((item) => item.node.stepId === stepId)?.node;
  const updated = flatten(next.steps).find((item) => item.node.stepId === stepId)?.node;
  if (!plan.value) return;
  // An annotation response belongs to the Step that initiated it. Merge only that Step;
  // never reset another Step's draft or selection if the user has moved on meanwhile.
  if (!current || !updated || !plan.value) {
    applyPlan(next);
    return;
  }
  current.annotations = updated.annotations;
  plan.value.issues = next.issues;
  plan.value.warnings = next.warnings;
}

function applyStepPatch(next: AuthoringPlanDocument, stepId: string) {
  const current = flatSteps.value.find((item) => item.node.stepId === stepId)?.node;
  const updated = flatten(next.steps).find((item) => item.node.stepId === stepId)?.node;
  if (!current || !updated || !plan.value) {
    applyPlan(next);
    return;
  }
  current.name = updated.name;
  current.enabled = updated.enabled;
  current.parameters = updated.parameters;
  current.annotations = updated.annotations;
  plan.value.issues = next.issues;
  plan.value.warnings = next.warnings;
  syncStepDraft();
}
async function selectStep(stepId: string) {
  selectedStepId.value = stepId;
  syncStepDraft();
  await ensureStepAnnotations(stepId);
}
function syncStepDraft() {
  userSelectedResources.value = new Set();
  const node = selectedStep.value?.node;
  if (!node) return;
  stepDraft.name = node.name; stepDraft.enabled = node.enabled; stepDraft.params = Object.fromEntries(node.parameters.map((p) => [p.name, p.value])); stepDirty.value = false;
}
const selectedUnresolvedResourceNames = computed(() => [...unresolvedResourceNames(plan.value?.issues, selectedStepId.value ?? '')]
  .filter((name) => !userSelectedResources.value.has(name)));
const stepDisplayParams = computed(() => {
  const display = { ...stepDraft.params };
  const node = selectedStep.value?.node;
  if (!node || !selectedStepId.value) return display;
  const unresolved = unresolvedResourceNames(plan.value?.issues, selectedStepId.value);
  for (const parameter of node.parameters) {
    if (!isResourceParameterType(parameter.typeName)
      || !unresolved.has(parameter.name)
      || userSelectedResources.value.has(parameter.name)) continue;
    display[parameter.name] = parameter.typeName === 'resource-list' ? '[]' : '';
  }
  return display;
});
function onStepParameter(name: string, value: string) {
  stepDraft.params = { ...stepDraft.params, [name]: value };
  stepDirty.value = true;
  const parameter = selectedStep.value?.node.parameters.find((candidate) => candidate.name === name);
  if (!parameter || !isResourceParameterType(parameter.typeName)) return;
  const next = new Set(userSelectedResources.value);
  if (hasResourceSelection(value)) next.add(name);
  else next.delete(name);
  userSelectedResources.value = next;
}
function onStepResourceSelected(name: string) {
  const next = new Set(userSelectedResources.value);
  if (hasResourceSelection(stepDraft.params[name])) next.add(name);
  else next.delete(name);
  userSelectedResources.value = next;
}

function annotationWriteError(reason: unknown): string {
  const fallback = reason instanceof Error ? reason.message : String(reason);
  // AuthoringApiError keeps the full response body for diagnostics. Prefer the
  // server's specific explanation for the inline field tooltip when available.
  const separator = fallback.indexOf(': {');
  if (separator < 0) return fallback;
  try {
    const body = JSON.parse(fallback.slice(separator + 2)) as {
      details?: unknown; Details?: unknown; message?: unknown; Message?: unknown;
    };
    const detail = body.details ?? body.Details;
    const message = body.message ?? body.Message;
    if (typeof detail === 'string' && detail.trim()) return detail.trim();
    if (typeof message === 'string' && message.trim()) return message.trim();
  } catch {
    // Not a JSON error body; keep the original diagnostic text.
  }
  return fallback;
}

function onResourceSelected(update: AuthoringAnnotationUpdate) {
  if (!sessionId.value || !selectedStepId.value || update.userSelected === undefined) return;
  // Resource annotations are resolved by the authoritative Apply transaction, not
  // by a field-level setter. Do not require the currently rendered tree to expose
  // the node again here: a selection may come from a headless/enabled wrapper or
  // from the parameter fallback and must still update the same Step-local draft.
  if (unresolvedResourceNames(plan.value?.issues, selectedStepId.value).has(update.member)) {
    onAnnotationUpdate(update);
  }
}

function onAnnotationUpdate(update: AuthoringAnnotationUpdate) {
  if (!sessionId.value || !selectedStepId.value) return;
  const sid = sessionId.value;
  const stepId = selectedStepId.value;
  const path = update.path || update.member;
  // Resource annotations are resolved by the authoritative Apply transaction, not
  // by a field-level setter. Until then, keep the choice local just like the
  // resource fields rendered by ParameterEditor.
  const unresolved = unresolvedResourceNames(plan.value?.issues, stepId);
  const annotation = findAnnotationByPath(selectedStep.value?.node.annotations, path);
  if (unresolved.has(update.member) && update.userSelected !== undefined) {
    const value = update.value ?? '';
    stepDraft.params = { ...stepDraft.params, [update.member]: value };
    stepDirty.value = true;
    const selected = new Set(userSelectedResources.value);
    if (hasResourceSelection(value)) selected.add(update.member);
    else selected.delete(update.member);
    userSelectedResources.value = selected;
    if (annotation) markAnnotationChoice(annotation, value);
    error.value = '';
    return;
  }
  const compact = ['setcell', 'setnested', 'add', 'insert', 'remove', 'setresources']
    .includes(update.operation ?? '');
  if (!compact) {
    annotationBlockingWrites++;
    busy.value = true;
  }
  const ticket = annotationWrites.begin(stepId, path);
  annotationPending.value++;
  annotationWriteVersion.value++;
  error.value = '';
  void annotationQueue.enqueue(async () => {
    try {
      const result = await authoringApi.setAnnotation(
        sid,
        stepId,
        update.member,
        update.value,
        update.isEnabled,
        update.operation,
        update.index,
        update.column,
        update.menuIndex,
        update.nestedMember,
        compact,
        update.values
      );
      // Use the originating Step, never the current selection: the operator may have
      // switched Steps while this write was in flight.
      applyAnnotationPatch(result, stepId);
      annotationWrites.succeed(ticket);
    } catch (reason) {
      // Keep the draft and show this field's failure immediately. A response for another
      // field or an older request must not clear or overwrite it.
      annotationWrites.fail(ticket, annotationWriteError(reason));
    } finally {
      annotationPending.value = Math.max(0, annotationPending.value - 1);
      annotationWriteVersion.value++;
      if (!compact) annotationBlockingWrites = Math.max(0, annotationBlockingWrites - 1);
      if (annotationBlockingWrites === 0 && annotationPending.value === 0) busy.value = false;
    }
  });
}

function openParameterManager(filterStepId?: string, focusName?: string | null, focusScopeStepId?: string | null) {
  if (!plan.value) return;
  parameterManagerFilterStepId.value = filterStepId;
  parameterManagerFocusName.value = focusName ?? null;
  parameterManagerFocusScopeStepId.value = focusScopeStepId;
  parameterManagerOpen.value = true;
}

function openParameterManagerForStep() {
  if (!selectedStepId.value) return;
  openParameterManager(selectedStepId.value);
}

function editScopedParameter(parameter: AuthoringParameterInfo) {
  openParameterManager(undefined, parameter.name, parameter.scopeStepId);
}

function beginParameterize(node: AuthoringAnnotationNode, scopeStepId: string | null) {
  const step = selectedStep.value?.node;
  if (!step) return;
  parameterCreateRequest.value = {
    stepId: step.stepId,
    stepPath: step.path,
    member: node.name,
    memberDisplayName: node.displayName,
    suggestedName: node.displayName,
    defaultScopeStepId: scopeStepId
  };
  parameterCreateOpen.value = true;
}

async function onParameterAction(payload: { node: AuthoringAnnotationNode; action: ParameterAction }) {
  if (!sessionId.value || !plan.value || busy.value) return;
  const node = payload.node;
  if (payload.action === 'parameterize') {
    beginParameterize(node, selectedStep.value?.node.parentStepId ?? null);
    return;
  }
  if (payload.action === 'parameterize-testplan') {
    beginParameterize(node, null);
    return;
  }
  if (payload.action === 'edit-parameter') {
    if (!node.parameterName) return;
    openParameterManager(undefined, node.parameterName, node.parameterScopeStepId ?? null);
    return;
  }
  if (payload.action === 'unparameterize') {
    if (!node.parameterName || !selectedStep.value) return;
    const stepId = selectedStep.value.node.stepId;
    busy.value = true;
    operationMessage.value = t('dev.applying');
    error.value = '';
    try {
      const next = await authoringApi.unbindParameter(
        sessionId.value,
        node.parameterScopeStepId ?? null,
        node.parameterName,
        stepId,
        node.name
      );
      onParameterChanged(next);
    } catch (reason) {
      await handleError(reason);
    } finally {
      busy.value = false;
      operationMessage.value = '';
    }
  }
}

function onParameterChanged(next: AuthoringPlanDocument) {
  applyPlan(next);
  dirty.value = true;
  statusMessage.value = t('dev.parameterUpdated');
}

async function onParameterLocate(binding: AuthoringParameterBinding) {
  parameterManagerOpen.value = false;
  await selectStep(binding.stepId);
}

async function onInputOutputAction(payload: { node: AuthoringAnnotationNode; action: InputOutputAction }) {
  if (!sessionId.value || !selectedStep.value || busy.value) return;
  const node = payload.node;
  const stepId = selectedStep.value.node.stepId;
  if (payload.action === 'unassign-output') {
    busy.value = true;
    operationMessage.value = t('dev.applying');
    error.value = '';
    try {
      onInputOutputChanged(await authoringApi.unassignInputOutput(sessionId.value, stepId, node.name));
    } catch (reason) {
      await handleError(reason);
    } finally {
      busy.value = false;
      operationMessage.value = '';
    }
    return;
  }
  if (payload.action === 'unbind-input-reference') {
    busy.value = true;
    operationMessage.value = t('dev.applying');
    error.value = '';
    try {
      onInputOutputChanged(await authoringApi.setInputReference(sessionId.value, stepId, node.name, null, null));
    } catch (reason) {
      await handleError(reason);
    } finally {
      busy.value = false;
      operationMessage.value = '';
    }
    return;
  }

  outputPickerNode.value = node;
  outputPickerOutputs.value = [];
  outputPickerError.value = '';
  outputPickerOpen.value = true;
  outputPickerLoading.value = true;
  try {
    outputPickerOutputs.value = await authoringApi.getAvailableOutputs(sessionId.value, stepId, node.name);
  } catch (reason) {
    outputPickerError.value = reason instanceof Error ? reason.message : String(reason);
  } finally {
    outputPickerLoading.value = false;
  }
}

async function onOutputSelected(output: AuthoringAvailableOutput) {
  const node = outputPickerNode.value;
  if (!sessionId.value || !selectedStep.value || !node) return;
  const stepId = selectedStep.value.node.stepId;
  busy.value = true;
  operationMessage.value = t('dev.applying');
  error.value = '';
  try {
    const next = node.isInputReference
      ? await authoringApi.setInputReference(sessionId.value, stepId, node.name, output.stepId, output.member)
      : await authoringApi.assignInputOutput(sessionId.value, stepId, node.name, output.stepId, output.member);
    onInputOutputChanged(next);
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
    operationMessage.value = '';
  }
}

function onInputOutputChanged(next: AuthoringPlanDocument) {
  applyPlan(next);
  dirty.value = true;
  statusMessage.value = t('dev.inputOutputUpdated');
}

async function onInputOutputLocate(stepId: string) {
  inputOutputPanelOpen.value = false;
  await selectStep(stepId);
}

async function waitForAnnotationWrites(): Promise<boolean> {
  for (let i = 0; i < 1200 && annotationPending.value > 0; i++)
    await new Promise((resolve) => setTimeout(resolve, 50));
  return annotationPending.value === 0;
}

function resetDebugState() {
  stopPolling();
  debugState.value = 'idle';
  currentStepId.value = null;
  pausedAtStepId.value = null;
  results.value = [];
  debugResultTables.value = [];
  pendingDebugLogs.length = 0;
  if (debugLogTimer) { clearTimeout(debugLogTimer); debugLogTimer = null; }
  logs.value = [];
  debugStepDurations.value = {};
  breakpoints.value = [];
}

async function closePlan() {
  if (!plan.value || busy.value || isDebugActive.value) return;
  if (dirty.value) {
    if (!window.confirm(t('dev.saveBeforeClose'))) return;
    busy.value = true;
    operationMessage.value = t('dev.saving');
  }
  try {
    if (dirty.value) {
      const result = await persistPlan(true);
      if (!isPlanSaved(result)) return;
    }
    plan.value = null;
    selectedStepId.value = '';
    stepDraft.name = '';
    stepDraft.enabled = true;
    stepDraft.params = {};
    userSelectedResources.value = new Set();
    stepDirty.value = false;
    dirty.value = false;
    resetDebugState();
    planWarningsDialog.value = false;
    planWarnings.value = [];
    statusMessage.value = t('dev.planClosed');
  } finally {
    if (busy.value) {
      busy.value = false;
      operationMessage.value = '';
    }
  }
}

function showPlanWarnings(warnings?: string[] | null) {
  if (!warnings?.length) return;
  planWarnings.value = warnings;
  planWarningsDialog.value = true;
}

async function openSelectedPlan() {
  if (!sessionId.value || !selectedPlanFile.value || plan.value) return;
  busy.value = true;
  openingPlan.value = true;
  try {
    const opened = await authoringApi.openPlan(sessionId.value, selectedPlanFile.value);
    resetDebugState();
    applyPlan(opened);
    showPlanWarnings(opened.warnings);
    dirty.value = false;
    statusMessage.value = opened.issues?.length
      ? t('dev.openIssues', { file: selectedPlanFile.value, count: opened.issues.length })
      : t('dev.openDone', { file: selectedPlanFile.value });
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
    openingPlan.value = false;
  }
}
function openNewPlanDialog() {
  newPlanFileName.value = '';
  newPlanDialog.value = true;
}

async function createPlan() {
  if (!sessionId.value || !newPlanFileName.value.trim()) return;
  busy.value = true;
  try {
    applyPlan(await authoringApi.newPlan(sessionId.value, newPlanFileName.value.trim()));
    selectedPlanFile.value = plan.value?.fileName ?? newPlanFileName.value.trim();
    resetDebugState();
    dirty.value = false;
    newPlanDialog.value = false;
    statusMessage.value = t('dev.newPlanCreated');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}
async function refreshPlans() { plans.value = await authoringApi.listPlans(); }
async function persistPlan(silent: boolean): Promise<PlanSaveResult> {
  if (!sessionId.value || !plan.value) return { status: 'invalid' };
  const currentPlan = plan.value;
  const fileName = currentPlan.fileName || selectedPlanFile.value;
  if (!fileName) { error.value = 'Save the plan with a file name first.'; return { status: 'invalid' }; }
  if (!silent && planIssueCount.value > 0) {
    if (!window.confirm(t('dev.saveIssueConfirm', { count: planIssueCount.value }))) return { status: 'cancelled' };
  }
  let savedFileName = fileName;
  try {
    const saved = await authoringApi.savePlan(sessionId.value, fileName);
    savedFileName = saved.fileName || currentPlan.fileName || fileName;
    applyPlan(saved);
    dirty.value = false;
  } catch (reason) {
    await handleError(reason);
    return { status: 'failed' };
  }
  // The plan and dirty flag are already committed. A list refresh is auxiliary and must not
  // turn a successful save into a failed result that would block Debug, close or refresh.
  try {
    await refreshPlans();
  } catch (reason) {
    await handleError(reason);
  }
  return { status: 'saved', fileName: savedFileName };
}

async function savePlan(silent = false): Promise<PlanSaveResult> {
  if (busy.value) return { status: 'invalid' };
  operationMessage.value = t('dev.saving');
  busy.value = true;
  try {
    const result = await persistPlan(silent);
    if (isPlanSaved(result) && !silent) statusMessage.value = t('dev.savedFile', { file: result.fileName });
    return result;
  } finally {
    busy.value = false;
    operationMessage.value = '';
  }
}
function openSaveAsDialog() {
  if (!sessionId.value || !plan.value) return;
  saveAsFileName.value = '';
  saveAsDialog.value = true;
}
async function savePlanAs() {
  if (!sessionId.value || !plan.value || busy.value) return;
  const fileName = saveAsFileName.value.trim();
  if (!fileName) return;
  const current = plan.value.fileName || selectedPlanFile.value;
  const candidate = fileName.includes('.') ? fileName : `${fileName}.TapPlan`;
  if (current && candidate.toLowerCase() === current.toLowerCase()) {
    error.value = t('dev.saveAsSameName');
    return;
  }
  if (planIssueCount.value > 0) {
    if (!window.confirm(t('dev.saveIssueConfirm', { count: planIssueCount.value }))) return;
  }
  operationMessage.value = t('dev.saving');
  busy.value = true;
  try {
    const saved = await authoringApi.savePlan(sessionId.value, fileName, true);
    applyPlan(saved);
    selectedPlanFile.value = saved.fileName ?? fileName;
    dirty.value = false;
    saveAsDialog.value = false;
    statusMessage.value = t('dev.savedAsFile', { file: saved.fileName ?? fileName });
    try {
      await refreshPlans();
    } catch (reason) {
      await handleError(reason);
    }
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
    operationMessage.value = '';
  }
}

async function refreshAll() {
  if (busy.value || isDebugActive.value) return;
  if (dirty.value && plan.value) {
    if (!window.confirm('The current plan has unsaved changes. Save it before refreshing?')) return;
  }
  busy.value = true;
  openingPlan.value = true;
  error.value = '';
  operationMessage.value = dirty.value && plan.value ? t('dev.saving') : '';
  try {
    if (dirty.value && plan.value) {
      const result = await persistPlan(true);
      if (!isPlanSaved(result)) return;
      operationMessage.value = '';
    }
    const oldSession = sessionId.value;
    const fileName = plan.value?.fileName ?? selectedPlanFile.value;
    sessionId.value = '';
    if (oldSession) await authoringApi.deleteSession(oldSession).catch(() => undefined);
    const session = await authoringApi.createSession();
    sessionId.value = session.sessionId;
    authoringEngine.value = session.engine ?? 'opentap';
    // Step types are loaded lazily from the Add Step dialog; opening a plan only needs the
    // types referenced by that plan, not the complete plugin catalog.
    const [planList, overview] = await Promise.all([
      authoringApi.listPlans(),
      authoringApi.getSettingsOverview()
    ]);
    stepTypes.value = [];
    stepTypesLoaded.value = false;
    plans.value = planList;
    applyOverview(overview);
    if (profileName.value) await authoringApi.selectSessionProfile(session.sessionId, profileName.value);
    await loadBench(profileName.value);
    resourceTypes.instrument = [];
    resourceTypes.dut = [];
    resourceTypes.connection = [];
    resourceTypes.resultListener = [];
    resetDebugState();
    if (fileName) {
      selectedPlanFile.value = fileName;
      const opened = await authoringApi.openPlan(session.sessionId, fileName);
      applyPlan(opened);
      showPlanWarnings(opened.warnings);
    } else if (plans.value.length) {
      selectedPlanFile.value = plans.value[0].fileName;
      const opened = await authoringApi.openPlan(session.sessionId, selectedPlanFile.value);
      applyPlan(opened);
      showPlanWarnings(opened.warnings);
    }
    dirty.value = false;
    statusMessage.value = t('dev.refreshed');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
    openingPlan.value = false;
    operationMessage.value = '';
  }
}

async function refreshAfterProfileSave() {
  if (!sessionId.value) return;
  const openPlanName = plan.value?.fileName;
  await authoringApi.selectSessionProfile(sessionId.value, profileName.value);
  stepTypes.value = await authoringApi.getStepTypes(sessionId.value);
  applyOverview(await authoringApi.getSettingsOverview());
  await loadBench(profileName.value);
  resourceTypes.instrument = [];
  resourceTypes.dut = [];
  resourceTypes.connection = [];
  resourceTypes.resultListener = [];
  // A closed TapPlan must stay closed. Do not reopen the previously selected file
  // just because the Bench profile was saved.
  if (!openPlanName || !plan.value) return;
  const opened = await authoringApi.openPlan(sessionId.value, openPlanName);
  applyPlan(opened);
  showPlanWarnings(opened.warnings);
}

async function saveSelectedStep() {
  if (!sessionId.value || !selectedStep.value) return;
  // Explicitly blur the active annotation/text field. Relying only on the click order
  // can allow Apply to run before the field's change/blur commit has started.
  if (document.activeElement instanceof HTMLElement) document.activeElement.blur();
  await nextTick();
  if (!(await waitForAnnotationWrites())) return;
  if (annotationWrites.hasErrors(selectedStep.value.node.stepId)) return;
  operationMessage.value = t('dev.applying');
  busy.value = true;
  try {
    const stepId = selectedStep.value.node.stepId;
    const parameters = buildApplyStepParameters(
      selectedStep.value.node.parameters,
      stepDraft.params,
      userSelectedResources.value,
      unresolvedResourceNames(plan.value?.issues, stepId)
    );
    const next = await authoringApi.applyStep(
      sessionId.value,
      stepId,
      stepDraft.name,
      stepDraft.enabled,
      parameters
    );
    applyStepPatch(next, stepId);
    dirty.value = true;
    stepDirty.value = false;
    statusMessage.value = t('dev.stepApplied');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
    operationMessage.value = '';
  }
}
async function openAddStepDialog() {
  if (!sessionId.value) return;
  if (!stepTypesLoaded.value) {
    busy.value = true;
    try {
      stepTypes.value = await authoringApi.getStepTypes(sessionId.value);
      stepTypesLoaded.value = true;
    } catch (reason) {
      await handleError(reason);
      return;
    } finally {
      busy.value = false;
    }
  }
  pendingStepType.value = null;
  newStepName.value = '';
  stepSearch.value = '';
  addAsChild.value = false;
  addingStep.value = false;
  stepAddedPulse.value = false;
  if (stepAddedPulseTimer) clearTimeout(stepAddedPulseTimer);
  addStepDialog.value = true;
}

async function addStep() {
  if (!sessionId.value || !pendingStepType.value || addingStep.value) return;
  addingStep.value = true;
  busy.value = true;
  try {
    const requestedName = newStepName.value.trim() || pendingStepType.value.displayName;
    const parentStepId = addAsChild.value && selectedStep.value?.node.canAcceptChildren ? selectedStep.value.node.stepId : undefined;
    const afterStepId = !parentStepId && selectedStep.value ? selectedStep.value.node.stepId : undefined;
    applyPlan(await authoringApi.addStep(sessionId.value, pendingStepType.value.typeName, requestedName, parentStepId, afterStepId));
    const matches = flatSteps.value.filter((item) => item.node.name === requestedName);
    const added = matches.length ? matches[matches.length - 1] : null;
    if (added) { selectedStepId.value = added.node.stepId; syncStepDraft(); }
    dirty.value = true;
    // Keep the dialog open and the Add button enabled so another Step type can be chosen.
    pendingStepType.value = null;
    newStepName.value = '';
    stepAddedPulse.value = true;
    if (stepAddedPulseTimer) clearTimeout(stepAddedPulseTimer);
    stepAddedPulseTimer = setTimeout(() => { stepAddedPulse.value = false; }, 550);
  } catch (reason) { await handleError(reason); } finally {
    addingStep.value = false;
    busy.value = false;
  }
}
async function removeStep() {
  if (!sessionId.value || !selectedStepId.value) return;
  busy.value = true;
  try { applyPlan(await authoringApi.removeStep(sessionId.value, selectedStepId.value)); dirty.value = true; statusMessage.value = t('dev.stepRemoved'); } catch (reason) { await handleError(reason); } finally { busy.value = false; }
}
function copyStep() {
  if (!selectedStep.value) return;
  void copyStepXml(selectedStep.value.node, false);
}
async function pasteStep() {
  if (!sessionId.value) return;
  const target = selectedStep.value?.node;
  busy.value = true;
  try {
    const xml = await readClipboardText();
    if (!xml) throw new Error(t('dev.clipboardEmpty'));
    applyPlan(await authoringApi.pasteStep(sessionId.value, xml, target?.stepId));
    dirty.value = true;
    statusMessage.value = t('dev.stepPasted');
  } catch (reason) { await handleError(reason); } finally { busy.value = false; }
}
function stepContains(parentId: string, stepId: string): boolean {
  const parent = flatSteps.value.find((item) => item.node.stepId === parentId)?.node;
  if (!parent) return false;
  return parent.children.some((child) => child.stepId === stepId || stepContains(child.stepId, stepId));
}

function onDragStart(event: DragEvent, step: AuthoringStepNode) {
  if (busy.value) {
    event.preventDefault();
    return;
  }
  draggedStepId.value = step.stepId;
  dropTargetId.value = '';
  if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move';

  // The virtual-scroll row is not a reliable native drag image in all browsers.
  // Use a clone of only the dragged row so the preview never contains the whole list.
  const item = event.currentTarget as HTMLElement | null;
  if (!item) return;
  const rect = item.getBoundingClientRect();
  const clone = item.cloneNode(true) as HTMLElement;
  clone.classList.add('step-drag-ghost');
  clone.style.position = 'fixed';
  clone.style.left = '-10000px';
  clone.style.top = '0';
  clone.style.width = `${rect.width}px`;
  clone.style.height = `${rect.height}px`;
  clone.style.margin = '0';
  clone.style.pointerEvents = 'none';
  clone.style.zIndex = '9999';
  clone.style.opacity = '0.92';
  clone.style.borderRadius = '4px';
  clone.style.background = getComputedStyle(item).backgroundColor || 'rgb(var(--v-theme-surface))';
  clone.style.boxShadow = '0 6px 18px rgba(0, 0, 0, 0.28)';
  document.body.appendChild(clone);
  dragGhost = clone;
  positionDragGhost(event);

  // Hide the native drag image; the cloned row above follows the pointer directly.
  // The transparent element must be attached and rendered, otherwise Chromium
  // falls back to the source row and can capture the whole virtual-scroll list.
  const transparent = document.createElement('div');
  transparent.className = 'step-drag-native-hidden';
  transparent.style.cssText = 'position:fixed;left:0;top:0;width:1px;height:1px;opacity:0.01;background:transparent;pointer-events:none;';
  document.body.appendChild(transparent);
  nativeDragGhost = transparent;
  event.dataTransfer?.setDragImage(transparent, 0, 0);
}

function positionDragGhost(event: DragEvent) {
  if (!dragGhost) return;
  const width = dragGhost.offsetWidth || parseFloat(dragGhost.style.width) || 240;
  const height = dragGhost.offsetHeight || parseFloat(dragGhost.style.height) || 58;
  const gap = 12;
  let left = event.clientX + gap;
  let top = event.clientY + 8;
  if (left + width > window.innerWidth - 8) left = event.clientX - width - gap;
  if (top + height > window.innerHeight - 8) top = event.clientY - height - 8;
  dragGhost.style.left = `${Math.max(8, left)}px`;
  dragGhost.style.top = `${Math.max(8, top)}px`;
}

function cleanupDragArtifacts() {
  dragGhost?.remove();
  nativeDragGhost?.remove();
  dragGhost = null;
  nativeDragGhost = null;
}

function onDragEnd() {
  cleanupDragArtifacts();
  draggedStepId.value = '';
  dropTargetId.value = '';
}

function onDragOver(event: DragEvent, target: AuthoringStepNode) {
  if (!draggedStepId.value || draggedStepId.value === target.stepId || stepContains(draggedStepId.value, target.stepId)) {
    dropTargetId.value = '';
    return;
  }
  const element = event.currentTarget as HTMLElement;
  const rect = element.getBoundingClientRect();
  if (rect.height <= 0) return;
  if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
  const ratio = (event.clientY - rect.top) / rect.height;
  let position: 'before' | 'after' | 'child' = ratio < 0.25 ? 'before' : ratio > 0.75 ? 'after' : 'child';
  if (position === 'child' && !target.canAcceptChildren) position = ratio < 0.5 ? 'before' : 'after';
  dropTargetId.value = target.stepId;
  dropPosition.value = position;
}

function onDragLeave(targetId: string) {
  if (dropTargetId.value === targetId) dropTargetId.value = '';
}

async function onDrop(target: AuthoringStepNode) {
  const sourceId = draggedStepId.value;
  let position = dropPosition.value;
  onDragEnd();
  if (!sourceId || sourceId === target.stepId || !sessionId.value) return;
  if (position === 'child' && !target.canAcceptChildren) position = 'after';
  busy.value = true;
  try {
    selectedStepId.value = sourceId;
    applyPlan(await authoringApi.moveStepTo(sessionId.value, sourceId, target.stepId, position));
    dirty.value = true;
    statusMessage.value = t('dev.stepMoved');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}
function onKeyDown(event: KeyboardEvent) {
  if (event.key === 'Escape' && contextMenu.value) {
    contextMenu.value = false;
    return;
  }
  const target = event.target as HTMLElement | null;
  if (target?.closest('input,textarea,select,.v-field,.v-overlay')) return;
  if (tab.value !== 'plan') return;
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'c') { event.preventDefault(); copyStep(); }
  else if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'v') { event.preventDefault(); void pasteStep(); }
  else if (event.key === 'Delete' && selectedStepId.value) { event.preventDefault(); void removeStep(); }
}

async function selectProfile(name: string) {
  const state = {
    sessionId: sessionId.value,
    currentProfile: profileName.value,
    targetProfile: name,
    busy: busy.value,
    debugActive: isDebugActive.value,
    hasPlan: !!plan.value
  };
  if (!canSwitchBenchProfile(state)) return;
  busy.value = true;
  try {
    const result = await switchBenchProfile(state, authoringApi);
    if (result.overview) applyOverview(result.overview);
    if (!result.ok) {
      await handleError(result.error);
      if (result.rollbackErrors?.length) {
        const details = result.rollbackErrors.map((reason) => reason instanceof Error ? reason.message : String(reason)).join('; ');
        const message = error.value || (result.error instanceof Error ? result.error.message : String(result.error));
        error.value = `${message} — profile rollback: ${details}`;
      }
      if (result.overview) await loadBench(profileName.value);
      return;
    }
    if (!result.overview) profileName.value = name;
    await loadBench(profileName.value);
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}
async function loadBench(name: string) { if (name) bench.value = await authoringApi.getBenchProfile(name); }
async function openProfileEditor() {
  if (!bench.value) await loadBench(profileName.value);
  if (!bench.value) return;
  profileEditName.value = bench.value.profileName;
  profileDraft.value = JSON.parse(JSON.stringify(bench.value)) as ProfileDraft;
  selectedProfileKind.value = 'instrument';
  selectedProfileResourceName.value = profileDraft.value.instruments[0]?.name ?? '';
  profileDialog.value = true;
}

async function selectBenchProfileForEdit(name: string) {
  if (!name) return;
  profileEditName.value = name;
  bench.value = await authoringApi.getBenchProfile(name);
  profileDraft.value = JSON.parse(JSON.stringify(bench.value)) as ProfileDraft;
  selectedProfileKind.value = 'instrument';
  selectedProfileResourceName.value = profileDraft.value.instruments[0]?.name ?? '';
}

function openNewProfileDialog() {
  newProfileName.value = '';
  newProfileDialog.value = true;
}

async function createNewProfile() {
  const name = newProfileName.value.trim();
  if (!name) return;
  busy.value = true;
  try {
    await authoringApi.createBenchProfile(name);
    settingsOverview.value = await authoringApi.getSettingsOverview();
    await selectBenchProfileForEdit(name);
    newProfileDialog.value = false;
    statusMessage.value = t('dev.profileCreated', { name });
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}

async function deleteEditingProfile() {
  if (!profileEditName.value) return;
  if (!window.confirm(`Delete Bench profile '${profileEditName.value}'?`)) return;
  busy.value = true;
  try {
    await authoringApi.deleteBenchProfile(profileEditName.value);
    settingsOverview.value = await authoringApi.getSettingsOverview();
    profileName.value = settingsOverview.value.currentProfile;
    const next = settingsOverview.value.profiles.find((profile) => profile.isCurrent)?.name
      ?? settingsOverview.value.profiles[0]?.name;
    if (next) {
      await selectBenchProfileForEdit(next);
      await loadBench(profileName.value);
      if (sessionId.value) await authoringApi.selectSessionProfile(sessionId.value, profileName.value).catch(() => undefined);
    } else {
      profileDraft.value = null;
      profileEditName.value = '';
    }
    statusMessage.value = t('dev.profileDeleted');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}
function selectProfileResource(name: string) {
  selectedProfileResourceName.value = name;
}
function openAddProfileResource(kind: 'instrument' | 'dut' | 'connection') {
  profileResourceKind.value = kind;
  pendingResourceType.value = null;
  resourceSearch.value = '';
  addProfileResourceDialog.value = true;
  void ensureResourceTypes(kind);
}
async function ensureResourceTypes(kind: 'instrument' | 'dut' | 'connection' | 'resultListener') {
  if (resourceTypes[kind].length === 0) resourceTypes[kind] = await authoringApi.getSettingResourceTypes(kind);
}
function chooseProfileResourceType(type: SettingPluginTypeDto) {
  pendingResourceType.value = type;
}

function addProfileResource() {
  if (!pendingResourceType.value || !profileDraft.value) return;
  const resource = resourceFromType(pendingResourceType.value, pendingResourceType.value.displayName);
  if (profileResourceKind.value === 'instrument') profileDraft.value.instruments.push(resource);
  else if (profileResourceKind.value === 'dut') profileDraft.value.duts.push(resource);
  else profileDraft.value.connections.push(resource);
  selectedProfileKind.value = profileResourceKind.value;
  selectedProfileResourceName.value = resource.name;
  pendingResourceType.value = null;
  statusMessage.value = t('dev.resourceAdded');
}
function renameSelectedProfileResource(name: string) {
  if (!selectedProfileResource.value || !name.trim()) return;
  selectedProfileResource.value.name = name;
  selectedProfileResourceName.value = name;
}

function onProfileResourceParameter(name: string, value: string) {
  if (!selectedProfileResource.value) return;
  selectedProfileResource.value.parameters = updateSettingParameter(selectedProfileResource.value.parameters, name, value);
  statusMessage.value = t('dev.resourceUpdated');
}
function removeSelectedProfileResource() {
  if (selectedProfileResourceName.value) removeProfileResourceByName(selectedProfileResourceName.value);
}

function removeProfileResourceByName(name: string) {
  if (!profileDraft.value) return;
  const bucket = selectedProfileKind.value === 'instrument' ? profileDraft.value.instruments
    : selectedProfileKind.value === 'dut' ? profileDraft.value.duts : profileDraft.value.connections;
  const index = bucket.findIndex((item) => item.name === name);
  if (index >= 0) bucket.splice(index, 1);
  if (selectedProfileResourceName.value === name) selectedProfileResourceName.value = bucket[0]?.name ?? '';
  statusMessage.value = t('dev.resourceRemoved');
}
async function saveProfile() {
  if (!profileDraft.value) return;
  const obsolete = profileDraft.value.diagnostics?.filter((message) => message.includes('obsolete')) ?? [];
  if (obsolete.length > 0 && !window.confirm(`The Bench XML contains values no longer present in the DLL:\n\n${obsolete.join('\n')}\n\nSave and remove them?`)) return;
  busy.value = true;
  try {
    const savedName = profileDraft.value.profileName;
    bench.value = await authoringApi.saveBenchProfile(savedName, { instruments: profileDraft.value.instruments, duts: profileDraft.value.duts, connections: profileDraft.value.connections });
    profileDraft.value = JSON.parse(JSON.stringify(bench.value)) as ProfileDraft;
    profileEditName.value = savedName;
    settingsOverview.value = await authoringApi.getSettingsOverview();
    if (savedName === profileName.value && !dirty.value) {
      await refreshAfterProfileSave();
      statusMessage.value = t('dev.profileSaved');
    } else {
      statusMessage.value = t('dev.profileSavedOnly');
    }
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}

function openComponentEditor() {
  if (!selectedComponentType.value) return;
  componentEditorType.value = selectedComponentType.value;
  componentDialog.value = true;
}

async function onSharedComponentSaved() {
  try {
    settingsOverview.value = await authoringApi.getSettingsOverview();
  } catch (reason) {
    await handleError(reason);
  }
}
async function openAddComponentDialog() {
  busy.value = true;
  try {
    availableComponents.value = await authoringApi.getAvailableComponents();
    selectedAvailableComponent.value = '';
    addComponentDialog.value = true;
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}
async function addComponent() {
  if (!selectedAvailableComponent.value) return;
  busy.value = true;
  try {
    const created = await authoringApi.createComponent(selectedAvailableComponent.value);
    settingsOverview.value = await authoringApi.getSettingsOverview();
    selectedComponentType.value = created.typeName;
    addComponentDialog.value = false;
    statusMessage.value = t('dev.componentCreated', { name: created.displayName });
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}
let breakpointSync: Promise<void> | null = null;

function requestBreakpointSync() {
  if (!sessionId.value || !isDebugActive.value) return;
  breakpointSync = authoringApi.setDebugBreakpoints(sessionId.value, breakpoints.value)
    .then(() => undefined)
    .catch(async (reason) => { await handleError(reason); })
    .finally(() => { breakpointSync = null; });
}

async function toggleBreakpoint(stepId: string) {
  breakpoints.value = breakpoints.value.includes(stepId)
    ? breakpoints.value.filter((id) => id !== stepId)
    : [...breakpoints.value, stepId];
  requestBreakpointSync();
  await breakpointSync;
}

async function clearBreakpoints() {
  breakpoints.value = [];
  requestBreakpointSync();
  await breakpointSync;
}
function contextNodeFromEvent(event: MouseEvent): AuthoringStepNode | null {
  const element = (event.target as Element | null)?.closest('[data-step-id]');
  const stepId = element?.getAttribute('data-step-id');
  return stepId ? flatSteps.value.find((item) => item.node.stepId === stepId)?.node ?? null : null;
}

function showContextMenu(event: MouseEvent, node: AuthoringStepNode, mode: 'plan' | 'debug') {
  contextMode.value = mode;
  contextX.value = event.clientX;
  contextY.value = event.clientY;
  contextStep.value = node;
  selectedStepId.value = node.stepId;
  contextMenu.value = true;
}

function onPlanContextMenu(event: MouseEvent) {
  const node = contextNodeFromEvent(event);
  if (node) showContextMenu(event, node, 'plan');
}

function onStepListContextMenu(event: MouseEvent) {
  const node = contextNodeFromEvent(event);
  if (node) showContextMenu(event, node, 'debug');
}

async function writeClipboardText(text: string) {
  if (navigator.clipboard?.writeText) {
    try {
      await navigator.clipboard.writeText(text);
      return;
    } catch {
      // Fall through to the legacy copy path when clipboard permission is denied.
    }
  }
  const textarea = document.createElement('textarea');
  textarea.value = text;
  textarea.style.position = 'fixed';
  textarea.style.opacity = '0';
  document.body.appendChild(textarea);
  textarea.select();
  const copied = document.execCommand('copy');
  textarea.remove();
  if (!copied) throw new Error(t('dev.clipboardUnavailable'));
}

async function readClipboardText() {
  if (!navigator.clipboard?.readText) throw new Error(t('dev.clipboardUnavailable'));
  return (await navigator.clipboard.readText()).trim();
}

async function copyStepXml(step: AuthoringStepNode, closeMenu = true): Promise<boolean> {
  if (!sessionId.value) return false;
  busy.value = true;
  try {
    const result = await authoringApi.getStepXml(sessionId.value, step.stepId);
    await writeClipboardText(result.xml);
    if (closeMenu) contextMenu.value = false;
    statusMessage.value = t('dev.stepCopied');
    return true;
  } catch (reason) {
    await handleError(reason);
    return false;
  } finally {
    busy.value = false;
  }
}

async function copyContextStep(closeMenu = true): Promise<boolean> {
  const step = contextStep.value;
  if (!step) return false;
  return copyStepXml(step, closeMenu);
}

async function cutContextStep() {
  const step = contextStep.value;
  if (!step || !sessionId.value) return;
  if (!await copyContextStep(false)) return;
  busy.value = true;
  try {
    applyPlan(await authoringApi.removeStep(sessionId.value, step.stepId));
    contextMenu.value = false;
    dirty.value = true;
    statusMessage.value = t('dev.stepRemoved');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}

async function pasteContextStep() {
  const target = contextStep.value;
  if (!target || !sessionId.value) return;
  busy.value = true;
  try {
    const xml = await readClipboardText();
    if (!xml) throw new Error(t('dev.clipboardEmpty'));
    applyPlan(await authoringApi.pasteStep(sessionId.value, xml, target.stepId));
    contextMenu.value = false;
    dirty.value = true;
    statusMessage.value = t('dev.stepPasted');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}

async function deleteContextStep() {
  const step = contextStep.value;
  if (!step || !sessionId.value) return;
  busy.value = true;
  try {
    applyPlan(await authoringApi.removeStep(sessionId.value, step.stepId));
    contextMenu.value = false;
    dirty.value = true;
    statusMessage.value = t('dev.stepRemoved');
  } catch (reason) {
    await handleError(reason);
  } finally {
    busy.value = false;
  }
}

function contextToggleBreakpoint() { if (contextStep.value) toggleBreakpoint(contextStep.value.stepId); }
function contextRunStep() { if (contextStep.value) { selectedStepId.value = contextStep.value.stepId; void startDebug('single'); } }
function contextJump() { if (contextStep.value) { selectedStepId.value = contextStep.value.stepId; void jumpDebug(); } }

async function startDebug(mode: 'run' | 'single') {
  if (!sessionId.value || !plan.value) return;
  if (mode === 'run' && debugState.value === 'paused') {
    // Continue from the current breakpoint to the next one. Do not reset results,
    // logs or breakpoints as a fresh run would.
    await resumeDebug();
    return;
  }
  if (mode === 'single' && !selectedStepId.value) { error.value = 'Select a step to run.'; return; }
  busy.value = true;
  operationMessage.value = t('dev.saving');
  try {
    if (dirty.value) {
      const saved = await persistPlan(true);
      if (!isPlanSaved(saved)) return;
    }
    operationMessage.value = '';
    if (!plan.value?.fileName) throw new Error('Save the plan before running.');
    if (!profileName.value) throw new Error('Select a Bench profile before running.');
  results.value = []; debugResultTables.value = []; pendingDebugLogs.length = 0; if (debugLogTimer) { clearTimeout(debugLogTimer); debugLogTimer = null; } logs.value = []; debugStepDurations.value = {}; debugState.value = 'starting'; currentStepId.value = null; pausedAtStepId.value = null;
    await authoringApi.startDebug(sessionId.value, { fileName: plan.value.fileName, profileId: profileName.value, breakpoints: breakpoints.value, mode, stepId: mode === 'single' ? selectedStepId.value : undefined });
    startPolling();
  } catch (reason) { await handleError(reason); } finally { busy.value = false; operationMessage.value = ''; }
}
async function runDebugCommand(command: () => Promise<AuthoringDebugStatus>, message: string) {
  if (!sessionId.value) return;
  try {
    if (breakpointSync) await breakpointSync;
    await command();
    statusMessage.value = message;
  } catch (reason) { await handleError(reason); }
}
async function pauseDebug() { await runDebugCommand(() => authoringApi.pauseDebug(sessionId.value), 'Pause requested.'); }
async function resumeDebug() { await runDebugCommand(() => authoringApi.resumeDebug(sessionId.value), 'Resumed.'); }
async function stepDebug() { await runDebugCommand(() => authoringApi.stepDebug(sessionId.value), 'Single step.'); }
async function jumpDebug() { if (!selectedStepId.value) return; await runDebugCommand(() => authoringApi.jumpDebug(sessionId.value, selectedStepId.value), 'Jump requested.'); }
async function abortDebug() { await runDebugCommand(() => authoringApi.abortDebug(sessionId.value), 'Abort requested.'); }
const debugEventPoller = new DebugEventPoller({
  fetchPage: (id, afterSequence) => authoringApi.events(id, afterSequence),
  applySnapshot: (response) => {
    debugState.value = response.debugState;
    currentStepId.value = response.currentStepId;
  },
  applyEvent: (event) => handleEvent(event),
  onError: (reason) => handleError(reason),
  getDebugState: () => debugState.value
});
function startPolling() { debugEventPoller.start(sessionId.value); }
function stopPolling() { debugEventPoller.stop(); }
function handleEvent(event: AuthoringEvent) {
  const payload = parsePayload(event.payloadJson);
  switch (event.type) {
    case 'debugState': debugState.value = String(payload.state ?? debugState.value); currentStepId.value = typeof payload.currentStepId === 'string' ? payload.currentStepId : null; pausedAtStepId.value = typeof payload.pausedAtStepId === 'string' ? payload.pausedAtStepId : null; break;
    case 'breakpointHit': pausedAtStepId.value = String(payload.stepId ?? ''); debugState.value = 'paused'; statusMessage.value = `Breakpoint: ${payload.stepName ?? payload.stepId}`; break;
    case 'stepStarted': currentStepId.value = String(payload.stepId ?? currentStepId.value ?? ''); break;
    case 'stepFinished': {
      // Keep the pointer on this Step until the next Step is announced or the
      // run reaches a terminal state. Clearing here makes the arrow flicker
      // away between consecutive steps.
      const stepId = String(payload.stepId ?? '');
      if (stepId) {
        const durationMs = Number(payload.durationMs ?? 0);
        debugStepDurations.value = {
          ...debugStepDurations.value,
          [stepId]: Number.isFinite(durationMs) ? `${durationMs} ms` : ''
        };
      }
      break;
    }
    case 'result': {
      const parsed = parseResultEventPayload(payload);
      const measurements = parsed.kind === 'v2' ? parsed.table.semanticMeasurements : null;
      if (parsed.kind === 'v2' && parsed.table.display.renderer === 'Measurement' && measurements?.length) {
        const table = parsed.table;
        if (!debugResultTables.value.some((existing) => existing.resultId === table.resultId)) debugResultTables.value.push(table);
        for (const measurement of measurements) {
          results.value.push({
            stepId: table.stepId ?? '',
            stepRunId: table.stepRunId,
            stepName: table.stepName,
            resultName: measurement.name,
            value: resultCellText(measurement.value, ''),
            low: resultCellText(measurement.low, ''),
            high: resultCellText(measurement.high, ''),
            unit: measurement.unit,
            verdict: parseExecutionVerdict(measurement.verdict),
            tableId: table.resultId,
            cells: table.display.rows[measurement.sourceRowIndex] ?? {}
          });
        }
      } else {
        const rows = parsed.kind === 'legacy'
          ? parsed.rows
          : Array.isArray(payload.rows)
            ? payload.rows as Record<string, unknown>[]
            : [];
        for (const row of rows) {
          results.value.push({
            stepId: String(row.stepId ?? payload.stepId ?? ''),
            stepRunId: String(row.stepRunId ?? payload.stepRunId ?? ''),
            stepName: String(row.stepName ?? payload.stepName ?? ''),
            resultName: String(row.resultName ?? payload.resultName ?? payload.tableName ?? ''),
            value: String(row.value ?? payload.value ?? ''),
            low: String(row.low ?? payload.low ?? ''),
            high: String(row.high ?? payload.high ?? ''),
            unit: String(row.unit ?? payload.unit ?? ''),
            verdict: String(row.verdict ?? payload.verdict ?? 'NotSet')
          });
        }
      }
      break;
    }
    case 'log':
      pendingDebugLogs.push({
        time: new Date(String(payload.timestamp ?? event.timestamp)).toLocaleTimeString('en-US', { hour12: false }),
        level: String(payload.level ?? 'Information'),
        message: String(payload.message ?? '')
      });
      scheduleDebugLogFlush();
      break;
    case 'runCompleted': debugState.value = String(payload.state ?? 'completed'); pausedAtStepId.value = null; statusMessage.value = `Debug run ${debugState.value}: ${payload.verdict ?? ''}`; break;
    case 'error': error.value = String(payload.message ?? 'Authoring runner error.'); break;
  }
}
function startDebugLogResize(event: PointerEvent) {
  if (event.button !== 0) return;
  debugResizeStartY = event.clientY;
  debugResizeStartHeight = debugLogHeight.value;
  window.addEventListener('pointermove', onDebugLogResize);
  window.addEventListener('pointerup', stopDebugLogResize, { once: true });
  event.preventDefault();
}

function onDebugLogResize(event: PointerEvent) {
  const next = debugResizeStartHeight - (event.clientY - debugResizeStartY);
  debugLogHeight.value = Math.max(100, Math.min(window.innerHeight - 260, next));
}

function stopDebugLogResize() {
  window.removeEventListener('pointermove', onDebugLogResize);
}

function scheduleDebugLogFlush() {
  if (debugLogTimer) return;
  debugLogTimer = setTimeout(() => {
    debugLogTimer = null;
    if (!pendingDebugLogs.length) return;
    logs.value.push(...pendingDebugLogs);
    pendingDebugLogs.length = 0;
    if (logs.value.length > 500) logs.value.splice(0, logs.value.length - 500);
  }, 100);
}
function parsePayload(value: string): Record<string, unknown> { try { const parsed = JSON.parse(value) as unknown; return parsed && typeof parsed === 'object' ? parsed as Record<string, unknown> : {}; } catch { return {}; } }
</script>

<style scoped>
.context-menu {
  position: fixed;
  z-index: 2400;
}

.step-list :deep(.v-list-item.drop-before) {
  box-shadow: inset 0 3px 0 rgb(var(--v-theme-primary));
}

.step-list :deep(.v-list-item.drop-after) {
  box-shadow: inset 0 -3px 0 rgb(var(--v-theme-primary));
}

.step-list :deep(.v-list-item.drop-child) {
  background: rgba(var(--v-theme-primary), 0.14);
  box-shadow: inset 0 0 0 2px rgb(var(--v-theme-primary));
}

.login-root { background: radial-gradient(circle at 30% 20%, #1e4f8c, #0a1d33 70%); }
.login-card { margin: 10vh auto; border-top: 5px solid #2563b4; }
.dev-root { background: rgb(var(--v-theme-background)); min-height: calc(100vh - 48px); }
.dev-toolbar { background: #fff; border: 1px solid #c7d7ec; padding: 8px 10px; }
.toolbar-row { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.dev-tabs { min-width: 280px; }
.dev-tabs :deep(.v-tab) { text-transform: none; }
/* Keep the dismiss affordance the same compact size as floating notifications. */
.plan-issue-banner :deep(.v-alert__close) { opacity: 1; }
.plan-issue-banner :deep(.v-alert__close .v-icon) { opacity: 1 !important; }
.brand-block { min-width: 190px; }
.dev-title { font-size: 17px; font-weight: 800; color: #123a6b; line-height: 1.2; }
.plan-select { max-width: 250px; min-width: 190px; }
.profile-select { max-width: 200px; min-width: 150px; }
.component-select { max-width: 220px; min-width: 170px; }
.dev-loading-card { display: flex; flex-direction: column; align-items: center; gap: 14px; padding: 24px 30px; border-radius: 12px; background: #fff; box-shadow: 0 12px 36px rgba(15, 42, 78, .18); }
.dev-loading-text { color: #355276; font-weight: 600; }
.dev-window { height: calc(100vh - 200px); min-height: 520px; overflow: hidden; }
.dev-window :deep(.v-window-item) { height: 100%; overflow: hidden; }
.dev-window :deep(.v-row.fill-height) { height: 100%; min-height: 0; }
.dev-window :deep(.v-col) { height: 100%; min-height: 0; }
.panel-card { border: 1px solid #c7d7ec; height: 100%; display: flex; flex-direction: column; min-height: 0; overflow: hidden; }
.debug-body { display: flex; flex: 1 1 0; flex-direction: column; min-height: 0; height: 100%; overflow: hidden; }
.debug-results { display: flex; flex: 1 1 0; flex-direction: column; min-height: 0; overflow: hidden; }
.debug-results :deep(.v-table) { flex: 1 1 0; min-height: 0; height: 100%; max-height: 100%; overflow: hidden; }
.debug-results :deep(.v-table__wrapper) { flex: 1 1 0; height: 100%; min-height: 0; overflow: auto; }
.debug-table { height: 100%; min-height: 0; max-height: 100%; overflow: hidden; }
.debug-table :deep(table) { min-width: 900px; }
.debug-table :deep(th), .debug-table :deep(td) { white-space: nowrap; }
.debug-splitter { flex: 0 0 7px; cursor: row-resize; border-top: 1px solid #cbd5e1; border-bottom: 1px solid #cbd5e1; background: #eef4fb; }
.debug-splitter:hover { background: #dbeafe; }
.debug-log-area { display: flex; flex: 0 0 auto; flex-direction: column; min-height: 0; overflow: hidden; }
.debug-log-toolbar { flex: 0 0 auto; }
.debug-log { display: flex; flex: 1 1 auto; flex-direction: column; min-height: 0; overflow: hidden; }
.panel-title { background: rgb(var(--v-theme-primary)); color: #fff; font-size: 14px; min-height: 38px; display: flex; align-items: center; justify-content: space-between; padding: 0 12px; }
.step-list { height: calc(100vh - 300px); max-height: calc(100vh - 300px); overflow: hidden; }
.step-virtual { height: 100%; }
.step-list :deep(.v-list-item) { position: relative; }
.step-title { font-weight: 700; }
.breakpoint-slot {
  position: relative;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
}
.step-pause-arrow {
  position: absolute;
  inset: 50% auto auto 50%;
  transform: translate(-50%, -50%);
  z-index: 2;
  color: #713f12 !important;
  background: #facc15;
  border: 1px solid #b45309;
  border-radius: 50%;
  box-shadow: 0 0 0 1px rgba(255,255,255,.8);
  padding: 1px;
  pointer-events: none;
}
.bench-three-pane { display: grid; grid-template-columns: 190px 300px minmax(0, 1fr); gap: 10px; min-height: 440px; }
.bench-file-list { border: 1px solid #d7e0ee; border-radius: 8px; background: #f8fbff; }
.bench-resource-pane { border: 1px solid #d7e0ee; border-radius: 8px; padding: 6px; max-height: 58vh; overflow: auto; }
.bench-parameter-pane { border: 1px solid #d7e0ee; border-radius: 8px; padding: 10px; max-height: 58vh; overflow: auto; }
.step-list :deep(.v-list-item-subtitle) { font-size: 11px; opacity: .8; }
.step-editor { max-height: calc(100vh - 300px); overflow: auto; padding-top: 18px !important; }
.step-name-row { height: auto !important; margin-inline: 0; }
.step-enable-switch { margin-inline-start: 10px; }
.resource-heading { display: flex; align-items: center; justify-content: space-between; font-size: 12px; font-weight: 700; color: #526b8f; text-transform: uppercase; letter-spacing: .03em; border-bottom: 1px solid #e2eaf5; }
.profile-bucket { margin-bottom: 14px; }
.debug-toolbar { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
.debug-table :deep(th) { background: #f1f6fd; font-size: 11px; }
.debug-table :deep(td) { font-size: 11.5px; }
.debug-table :deep(th.numeric-col), .debug-table :deep(td.numeric-cell) { text-align: right; }
.debug-step-cell { font-weight: 700; vertical-align: top; white-space: nowrap; }
.debug-result-value { font-weight: 600; }
.debug-log { background: #0b1220; color: #dbeafe; font-family: Consolas, monospace; }
.debug-log-line { display: flex; gap: 7px; white-space: pre-wrap; word-break: break-word; content-visibility: auto; contain-intrinsic-size: 0 17px; }
.log-time { color: #7f93b5; min-width: 62px; }
.log-level { min-width: 70px; font-weight: 700; }
.log-warning .log-level { color: #fbbf24; } .log-error .log-level { color: #fca5a5; } .log-information .log-level { color: #86efac; } .log-debug .log-level { color: #7dd3fc; }
.pass-row { background: #dcfce7 !important; color: #14532d; } .fail-row { background: #fee2e2 !important; color: #7f1d1d; } .abort-row { background: #fef3c7 !important; color: #78350f; }
.empty-cell { text-align: center; color: #7a8aa3; padding: 12px; }
.type-list { border: 1px solid #d7e0ee; border-radius: 8px; }
.component-list-layout { display: grid; grid-template-columns: 300px minmax(0, 1fr); gap: 18px; min-height: 360px; }
.component-list-pane { border-right: 1px solid #e2eaf5; padding-right: 14px; }
.component-items { max-height: 430px; overflow: auto; }
.component-item-pane { min-width: 0; padding: 2px 4px; }
</style>
