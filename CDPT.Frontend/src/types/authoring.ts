import type { SettingParameterDto } from './settings';

export interface AuthoringPluginColumn {
  name: string;
  displayName: string;
  typeName: string;
  options: string[];
  readOnly: boolean;
}

export interface AuthoringPluginParameter {
  name: string;
  displayName: string;
  typeName: string;
  value: string;
  group: string | null;
  description: string | null;
  readOnly: boolean;
  options: string[];
  resourceTypeName?: string | null;
  resourceCandidates?: string[] | null;
  columns?: AuthoringPluginColumn[] | null;
  valueTypeName?: string | null;
}

export interface AuthoringPluginDescriptor {
  typeName: string;
  displayName: string;
  description: string | null;
  groups: string[];
  parameters: AuthoringPluginParameter[];
}

export interface AuthoringAnnotationChoice {
  id: string;
  displayName: string;
  description: string | null;
  value: string;
  selected: boolean;
}

export type AuthoringAnnotationKind =
  | 'string'
  | 'number'
  | 'bool'
  | 'available'
  | 'suggested'
  | 'multi'
  | 'enabled'
  | 'members'
  | 'collection'
  | 'method'
  | 'file'
  | 'directory'
  | 'custom'
  | 'break-condition';

export interface AuthoringAnnotationRow {
  cells: AuthoringAnnotationNode[];
}

export interface AuthoringFileEntry {
  name: string;
  fullPath: string;
  isDirectory: boolean;
  size: number;
}

export interface AuthoringFileValidation {
  fullPath: string;
  exists: boolean;
  isDirectory: boolean;
  isFile: boolean;
  parentExists: boolean;
  error?: string | null;
}

export interface AuthoringAnnotationMenuItem {
  id: string;
  name: string;
  icon: string | null;
  enabled: boolean;
  actionId?: string | null;
  group?: string | null;
}

export type AuthoringParameterState = 'parameterized' | 'unparameterized' | 'unsupported';

export interface AuthoringParameterBinding {
  stepId: string;
  stepName: string;
  stepPath: string;
  member: string;
  displayName: string;
  value: string | null;
  readOnly: boolean;
}

export interface AuthoringParameterInfo {
  name: string;
  displayName: string;
  typeName: string;
  value: string | null;
  scopeStepId: string | null;
  scopeKind: 'plan' | 'step';
  scopeName: string;
  scopePath: string | null;
  writable: boolean;
  bindings: AuthoringParameterBinding[];
}

export interface AuthoringInputOutputLink {
  inputStepId: string;
  inputMember: string;
  inputDisplayName: string;
  outputStepId: string;
  outputStepPath: string;
  outputMember: string;
  outputDisplayName: string;
  outputTypeName: string | null;
  availability: string | null;
}

export interface AuthoringInputReference {
  stepId: string;
  member: string;
  displayName: string;
  propertyName: string | null;
  sourceStepId: string | null;
  sourceStepPath: string | null;
  sourceMember: string | null;
  sourceDisplayName: string | null;
  sourceTypeName: string | null;
  connected: boolean;
}

export interface AuthoringAvailableOutput {
  stepId: string;
  stepPath: string;
  member: string;
  displayName: string;
  typeName: string;
  availability: string | null;
  compatible: boolean;
  reason: string | null;
  scopeStepId?: string | null;
  scopePath?: string | null;
}

export interface AuthoringInputOutputDocument {
  links: AuthoringInputOutputLink[];
  references: AuthoringInputReference[];
}

export interface AuthoringAnnotationNode {
  name: string;
  displayName: string;
  description: string | null;
  group: string | null;
  order: number;
  collapsed: boolean;
  readOnly: boolean;
  visible: boolean;
  enabled: boolean;
  errors: string[];
  kind: AuthoringAnnotationKind;
  value: string | null;
  valueTypeName: string | null;
  unit: string | null;
  options: AuthoringAnnotationChoice[] | null;
  members: AuthoringAnnotationNode[] | null;
  enabledValue: AuthoringAnnotationNode | null;
  enabledValueIsEnabled?: boolean | null;
  isFixedSize?: boolean | null;
  collectionRows?: AuthoringAnnotationRow[] | null;
  canAdd?: boolean | null;
  canRemove?: boolean | null;
  example?: string | null;
  valueDescription?: string | null;
  helpLink?: string | null;
  isFilePath?: boolean | null;
  isDirectoryPath?: boolean | null;
  pictureSource?: string | null;
  pictureDescription?: string | null;
  icons?: string[] | null;
  menuItems?: AuthoringAnnotationMenuItem[] | null;
  forwarded?: AuthoringAnnotationNode[] | null;
  hideOnMultiSelect?: boolean | null;
  customType?: string | null;
  collectionKind?: 'primitive' | 'object' | 'resource' | null;
  elementTypeName?: string | null;
  resourceCandidates?: AuthoringAnnotationChoice[] | null;
  stringEditable?: boolean | null;
  parameterState?: AuthoringParameterState | null;
  parameterName?: string | null;
  parameterScopeStepId?: string | null;
  parameterScopeKind?: 'plan' | 'step' | null;
  parameterScopeName?: string | null;
  isInput?: boolean;
  isOutput?: boolean;
  isInputReference?: boolean;
  inputSourceStepId?: string | null;
  inputSourceStepPath?: string | null;
  inputSourceMember?: string | null;
  inputSourceDisplayName?: string | null;
  inputAvailability?: string | null;
  outputConsumerCount?: number;
  inputOutputCanAssign?: boolean;
  inputOutputCanUnassign?: boolean;
  inputOutputReason?: string | null;
}

export interface AuthoringStepNode {
  stepId: string;
  name: string;
  typeName: string;
  displayName: string;
  enabled: boolean;
  path: string;
  parameters: AuthoringPluginParameter[];
  children: AuthoringStepNode[];
  typeFullName?: string | null;
  canAcceptChildren?: boolean;
  annotations?: AuthoringAnnotationNode[] | null;
  parentStepId?: string | null;
}

/** Field identity is the annotation path from the selected step, not the wire member name. */
export interface AuthoringAnnotationFieldState {
  error: string;
  pending: boolean;
}

export interface AuthoringAnnotationUpdate {
  member: string;
  value: string | null;
  /** True only when a resource option was explicitly chosen by the operator. */
  userSelected?: boolean;
  /** Full path from the edited Step's root. Added by AnnotationEditor. */
  path?: string;
  /** Multi-selection payload; null/undefined keeps using the scalar `value`. */
  values?: string[] | null;
  isEnabled?: boolean | null;
  operation?: string | null;
  index?: number | null;
  column?: string | null;
  menuIndex?: number | null;
  nestedMember?: string | null;
}

export interface AuthoringPlanIssue {
  stepId: string;
  message: string;
  parameter?: string | null;
}

export interface AuthoringPlanDocument {
  fileName: string | null;
  name: string;
  sourcePath: string | null;
  steps: AuthoringStepNode[];
  issues?: AuthoringPlanIssue[] | null;
  warnings?: string[] | null;
  parameters?: AuthoringParameterInfo[] | null;
  inputOutputLinks?: AuthoringInputOutputLink[] | null;
  inputReferences?: AuthoringInputReference[] | null;
}

export interface AuthoringPlanFile {
  fileName: string;
  name: string;
  fullPath: string;
  size: number;
  lastWriteTime: string;
}

export interface AuthoringProfileResource {
  kind: 'instrument' | 'dut' | 'resultListener' | 'connection';
  id: string;
  typeName: string;
  name: string;
  settings: Record<string, string>;
  enabled: boolean;
  /** Full OpenTAP metadata for new clients; old clients only send `settings`. */
  parameters?: SettingParameterDto[] | null;
  displayName?: string | null;
}

export interface AuthoringProfileSummary {
  profileId: string;
  name: string;
  version: string;
  description: string;
  profileState: string;
}

export interface AuthoringProfileDocument extends AuthoringProfileSummary {
  instruments: AuthoringProfileResource[];
  dut: AuthoringProfileResource[];
  resultListeners: AuthoringProfileResource[];
  /** null/undefined: preserve existing connections; [] explicitly clears them. */
  connections?: AuthoringProfileResource[] | null;
}

export interface AuthoringSessionResponse {
  sessionId: string;
  createdAt: string;
  state: string;
  engine?: string;
}

export interface LoginResponse {
  token: string;
  username: string;
  expiresAt: string;
}

export interface AuthoringDebugStatus {
  sessionId: string;
  state: string;
  currentStepId: string | null;
  pausedAtStepId: string | null;
  updatedAt: string;
}

export interface AuthoringEvent {
  sequence: number;
  type: string;
  payloadJson: string;
  timestamp: string;
}

export interface AuthoringEventsResponse {
  sessionId: string;
  events: AuthoringEvent[];
  lastSequence: number;
  debugState: string;
  currentStepId: string | null;
}

export interface AuthoringStepXmlResponse {
  xml: string;
}

export type ResourceKind = 'instrument' | 'dut' | 'resultListener';
