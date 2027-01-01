import type { ResultDisplayDefaultsDto } from './execution';

export interface SettingParameterDto {
  name: string;
  displayName: string;
  typeName: string;
  value: string;
  group: string | null;
  description: string | null;
  readOnly: boolean;
  options: string[];
  resourceTypeName?: string | null;
  resourceName?: string | null;
  resourceCandidates?: string[] | null;
}

export interface SettingResourceDto {
  name: string;
  typeName: string;
  displayName: string;
  parameters: SettingParameterDto[];
  enabled: boolean;
  diagnostics?: string[] | null;
}

export interface BenchProfileSummaryDto {
  name: string;
  isCurrent: boolean;
  instrumentCount: number;
  dutCount: number;
  connectionCount: number;
}

export interface BenchProfileDto {
  profileName: string;
  isCurrent: boolean;
  instruments: SettingResourceDto[];
  duts: SettingResourceDto[];
  connections: SettingResourceDto[];
  diagnostics?: string[] | null;
}

export interface ComponentSettingSummaryDto {
  typeName: string;
  displayName: string;
  groupName: string;
  isProfile: boolean;
  isList: boolean;
}

export interface ComponentSettingDto {
  typeName: string;
  displayName: string;
  groupName: string;
  isProfile: boolean;
  isList: boolean;
  parameters: SettingParameterDto[];
  items: SettingResourceDto[];
  diagnostics?: string[] | null;
  itemTypes?: SettingPluginTypeDto[] | null;
  filePath?: string | null;
}

export interface SettingsOverviewDto {
  currentProfile: string;
  profiles: BenchProfileSummaryDto[];
  components: ComponentSettingSummaryDto[];
  resultDisplay?: ResultDisplayDefaultsDto | null;
}

export interface SettingPluginTypeDto {
  typeName: string;
  displayName: string;
  description: string | null;
  groups: string[];
  parameters: SettingParameterDto[];
}
