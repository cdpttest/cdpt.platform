export interface PlanIssueBannerIdentity {
  stepId: string;
  message: string;
  parameter?: string | null;
}

export function buildPlanIssueBannerSignature(
  fileName: string | null | undefined,
  issues: readonly PlanIssueBannerIdentity[],
): string {
  if (!issues.length) return '';
  return JSON.stringify([
    fileName ?? '',
    ...issues.map((issue) => [issue.stepId, issue.parameter ?? '', issue.message]),
  ]);
}

export function isPlanIssueBannerVisible(signature: string, dismissedSignature: string): boolean {
  return !!signature && signature !== dismissedSignature;
}
