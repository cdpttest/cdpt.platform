/**
 * Pure terminal/display projection for the Execution store. This module intentionally has
 * no Vue/Pinia imports: the store keeps ownership of mutable refs and lifecycle side
 * effects, while the verdict rules remain independently testable.
 */
export type FinalRunVerdict = 'Pass' | 'Fail' | 'Abort' | 'Inconclusive';

type ItemStatus = 'Idle' | 'Running' | 'Pass' | 'Fail' | 'Abort' | 'Inconclusive' | 'NotSet';

export interface FinishRunProjectionInput {
  runState: string;
  finalVerdict: FinalRunVerdict | undefined;
  showLastCycleOnly: boolean;
  testItems: readonly { isLeaf: boolean; status: ItemStatus }[];
  stepResults: readonly { verdict: string }[];
}

export interface FinishedRunProjection {
  finalVerdict: FinalRunVerdict | undefined;
  summaryVerdict: FinalRunVerdict;
  runningItemStatus: 'Abort' | 'Inconclusive' | 'Fail';
}

const terminalVerdicts = new Set<FinalRunVerdict>(['Pass', 'Fail', 'Abort', 'Inconclusive']);
const isFinalVerdict = (value: string): value is FinalRunVerdict => terminalVerdicts.has(value as FinalRunVerdict);

export function resolveLatestCycleVerdict(
  testItems: readonly { isLeaf: boolean; status: ItemStatus }[],
  stepResults: readonly { verdict: string }[]
): FinalRunVerdict | undefined {
  const leafStatuses = testItems
    .filter((item) => item.isLeaf && terminalVerdicts.has(item.status as FinalRunVerdict))
    .map((item) => item.status);
  // Terminal leaf state belongs to the latest cycle. Only when no leaf reached a
  // terminal state do we use collected result verdicts.
  const verdicts = leafStatuses.length > 0
    ? leafStatuses
    : stepResults.map((item) => item.verdict).filter(isFinalVerdict);
  if (verdicts.includes('Abort')) return 'Abort';
  if (verdicts.includes('Fail')) return 'Fail';
  if (verdicts.includes('Inconclusive')) return 'Inconclusive';
  if (verdicts.includes('Pass')) return 'Pass';
  return undefined;
}

export function projectFinishedRun(input: FinishRunProjectionInput): FinishedRunProjection {
  let finalVerdict = input.finalVerdict;
  if (input.showLastCycleOnly && finalVerdict === 'Fail') {
    // OpenTAP keeps a Fail from an earlier execution of a repeated Step. Only this
    // Fail case is recomputed; other backend verdicts remain authoritative.
    finalVerdict = resolveLatestCycleVerdict(input.testItems, input.stepResults) ?? 'Fail';
  }

  const failedStep = input.stepResults.some((item) => item.verdict === 'Fail');
  const abortedStep = input.stepResults.some((item) => item.verdict === 'Abort');
  const passedStep = input.stepResults.some((item) => item.verdict === 'Pass');
  const inconclusiveStep = input.stepResults.some((item) => item.verdict === 'Inconclusive');
  const summaryVerdict = finalVerdict
    ?? (input.runState === 'Terminated' || abortedStep ? 'Abort'
      : input.runState === 'Failed' || failedStep ? 'Fail'
        : passedStep ? 'Pass'
          : inconclusiveStep || input.runState === 'Completed' ? 'Inconclusive'
            : 'Pass');
  // The summary verdict and Running-row cleanup intentionally follow different rules:
  // an explicit Pass on a terminated run can coexist with rows closed as Abort.
  const runningItemStatus = finalVerdict === 'Abort' || input.runState === 'Terminated'
    ? 'Abort'
    : finalVerdict === 'Inconclusive' ? 'Inconclusive' : 'Fail';

  return { finalVerdict, summaryVerdict, runningItemStatus };
}
