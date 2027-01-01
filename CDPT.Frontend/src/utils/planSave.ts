export type PlanSaveStatus = 'saved' | 'cancelled' | 'invalid' | 'failed';

export type PlanSaveResult =
  | { status: 'saved'; fileName: string }
  | { status: 'cancelled' | 'invalid' | 'failed' };

/** Only a confirmed successful save allows a dependent operation to continue. */
export function isPlanSaved(result: PlanSaveResult | null | undefined): result is { status: 'saved'; fileName: string } {
  return result?.status === 'saved';
}
