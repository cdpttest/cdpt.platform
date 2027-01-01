export interface ApplyStepParameterSource {
  name: string;
  typeName: string;
  value?: string;
}

export interface ApplyStepParameter {
  parameter: string;
  value: string | null;
  userSelected?: boolean;
}

export interface ApplyStepResourceIssue {
  stepId: string;
  parameter?: string | null;
}

const RESOURCE_TYPES = new Set(['resource', 'resource-list']);
const REAPPLY_TYPES = new Set([...RESOURCE_TYPES, 'object-list', 'break-condition', 'enabled']);

export function isResourceParameterType(typeName: string): boolean {
  return RESOURCE_TYPES.has(typeName);
}

/**
 * A resource edit counts as a selection only when it carries an actual value. In
 * particular, the empty serialized list used by resource-list editors is not a choice.
 */
export function hasResourceSelection(value: string | null | undefined): boolean {
  if (!value || !value.trim()) return false;
  const trimmed = value.trim();
  if (trimmed.startsWith('[')) {
    try {
      const parsed: unknown = JSON.parse(trimmed);
      return Array.isArray(parsed) && parsed.some((item) => {
        if (typeof item === 'string') return item.trim().length > 0;
        return item !== null && item !== undefined;
      });
    } catch {
      return false;
    }
  }
  return trimmed.split(',').some((item) => item.trim().length > 0);
}

export function unresolvedResourceNames(
  issues: ApplyStepResourceIssue[] | null | undefined,
  stepId: string
): Set<string> {
  return new Set((issues ?? [])
    .filter((issue) => issue.stepId === stepId && issue.parameter)
    .map((issue) => issue.parameter!));
}

/**
 * Builds the Apply Step parameter payload from the local draft. Resource fields keep
 * their existing re-apply behavior, but only an explicit operator selection is marked.
 */
export function buildApplyStepParameters(
  parameters: ApplyStepParameterSource[],
  draftValues: Record<string, string>,
  userSelectedResources: ReadonlySet<string>,
  unresolvedResources: ReadonlySet<string> = new Set()
): ApplyStepParameter[] {
  return parameters
    .filter((parameter) => {
      const draftValue = draftValues[parameter.name] ?? parameter.value ?? '';
      if (isResourceParameterType(parameter.typeName)
        && unresolvedResources.has(parameter.name)
        && !userSelectedResources.has(parameter.name)) return false;
      return draftValue !== parameter.value || REAPPLY_TYPES.has(parameter.typeName);
    })
    .map((parameter) => {
      const resource = isResourceParameterType(parameter.typeName);
      return {
        parameter: parameter.name,
        value: draftValues[parameter.name] ?? parameter.value ?? '',
        ...(resource ? { userSelected: userSelectedResources.has(parameter.name) } : {})
      };
    });
}
