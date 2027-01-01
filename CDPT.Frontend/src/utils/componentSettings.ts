import type { SettingParameterDto, SettingPluginTypeDto, SettingResourceDto } from '@/types/settings';

export function resourceFromType(type: SettingPluginTypeDto, name: string): SettingResourceDto {
  return {
    name,
    typeName: type.typeName,
    displayName: type.displayName,
    enabled: true,
    parameters: type.parameters.map((parameter) => ({ ...parameter }))
  };
}

/** Empty resource parameters require the operator's explicit confirmation before saving. */
export function unconfiguredComponentResources(
  component: { displayName: string; isList: boolean; parameters: SettingParameterDto[]; items: SettingResourceDto[] }
): string[] {
  const missing: string[] = [];
  const inspect = (owner: string, parameters: SettingParameterDto[]) => {
    for (const parameter of parameters) {
      if (parameter.typeName === 'resource' && !parameter.value.trim()) {
        missing.push(`${owner}.${parameter.displayName}`);
      }
    }
  };

  if (component.isList) {
    for (const item of component.items) {
      if (!item.enabled) continue;
      inspect(item.name || item.displayName || component.displayName, item.parameters);
    }
  } else {
    inspect(component.displayName, component.parameters);
  }
  return missing;
}

export function obsoleteComponentDiagnostics(diagnostics?: string[] | null): string[] {
  return diagnostics?.filter((message) => message.includes('obsolete')) ?? [];
}
