import type { SettingParameterDto } from '@/types/settings';

/**
 * Update a settings parameter while keeping the resource selection and its serialized
 * reference in sync. The runner reads both fields when resolving a resource.
 */
export function updateSettingParameter(
  parameters: SettingParameterDto[],
  name: string,
  value: string
): SettingParameterDto[] {
  return parameters.map((parameter) => {
    if (parameter.name !== name) return parameter;
    return parameter.typeName === 'resource'
      ? { ...parameter, value, resourceName: value }
      : { ...parameter, value };
  });
}
