/** A refusal: the tool declined to act, and changed nothing it was asked to change. Exit code 2. */
export class Refusal extends Error {
  constructor(reason, problems) {
    const list = Array.isArray(problems) ? problems : [problems]
    super(`refused (${reason}):\n  ${list.join('\n  ')}`)
    this.name = 'Refusal'
    this.reason = reason
    this.problems = list
  }
}

/** Throws a Refusal when there are problems. */
export function refuseIf(reason, problems) {
  if (problems.length > 0) {
    throw new Refusal(reason, problems)
  }
}
