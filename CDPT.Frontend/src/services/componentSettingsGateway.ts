import { authoringApi } from '@/services/authoringApi';
import { createExecutionApiClient } from '@/services/cdptApi';
import type { ComponentSettingDto, ComponentSettingSummaryDto, SettingResourceDto } from '@/types/settings';

export type ComponentSettingsSource = 'authoring' | 'execution';

export interface SaveComponentSettingsBody {
  parameters: ComponentSettingDto['parameters'];
  items: SettingResourceDto[];
}

/** The same generic component contract is supplied by both API surfaces. */
export interface ComponentSettingsGateway {
  list(): Promise<ComponentSettingSummaryDto[]>;
  get(typeName: string): Promise<ComponentSettingDto>;
  save(typeName: string, body: SaveComponentSettingsBody): Promise<ComponentSettingDto>;
}

const executionApi = createExecutionApiClient();

const gateways: Record<ComponentSettingsSource, ComponentSettingsGateway> = {
  authoring: {
    list: () => authoringApi.getComponents(),
    get: (typeName) => authoringApi.getComponent(typeName),
    save: (typeName, body) => authoringApi.saveComponent(typeName, body)
  },
  execution: {
    list: () => executionApi.getComponents(),
    get: (typeName) => executionApi.getComponent(typeName),
    save: (typeName, body) => executionApi.saveComponent(typeName, body)
  }
};

export function getComponentSettingsGateway(source: ComponentSettingsSource): ComponentSettingsGateway {
  return gateways[source];
}
