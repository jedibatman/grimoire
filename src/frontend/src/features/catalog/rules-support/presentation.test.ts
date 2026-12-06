import { describe, expect, it } from 'vitest'

import { assessmentSentence, count, coveredPercent, reasonId, rulesText, tierBadgeLabels, unavailableCopy } from './presentation'

describe('covered percentages', () => {
  it('shows one decimal place in en-US whatever the browser locale', () => {
    expect(coveredPercent(14, 97)).toBe('14.4%')
    expect(coveredPercent(1, 2)).toBe('50.0%')
    expect(coveredPercent(1, 3)).toBe('33.3%')
    expect(coveredPercent(14_400, 100_000)).toBe('14.4%')
    expect(count(33_383)).toBe('33,383')
  })

  it('shows "<0.1%" for a nonzero share that rounds to zero, and 0.1% at the boundary', () => {
    expect(coveredPercent(1, 33_383)).toBe('<0.1%')
    expect(coveredPercent(1, 2_001)).toBe('<0.1%')
    expect(coveredPercent(1, 2_000)).toBe('0.1%')
    expect(coveredPercent(0, 33_383)).toBe('0.0%')
  })

  it('shows ">99.9%" for a share short of all cards that rounds to one hundred', () => {
    expect(coveredPercent(33_382, 33_383)).toBe('>99.9%')
    expect(coveredPercent(1_999, 2_000)).toBe('>99.9%')
    expect(coveredPercent(1_998, 2_000)).toBe('99.9%')
    expect(coveredPercent(2_000, 2_000)).toBe('100.0%')
  })

  it('shows a dash for a format with no legal cards', () => {
    expect(coveredPercent(0, 0)).toBe('—')
  })
})

describe('rules support copy', () => {
  it('names each tier on the badge in words', () => {
    expect(tierBadgeLabels).toEqual({
      verified: 'Engine: Verified',
      covered: 'Engine: Covered',
      not_supported: 'Engine: Not Supported',
    })
  })

  it('says a verified card is also confirmed by a hand-written check', () => {
    const verified = assessmentSentence({ tier: 'verified', assessment: 'current', not_assessed_reason: null })
    expect(verified).toMatch(/^This card is covered/u)
    expect(verified).toMatch(/hand-written check also confirms it/u)
    expect(assessmentSentence({ tier: 'covered', assessment: 'current', not_assessed_reason: null })).not.toMatch(/hand-written/u)
  })

  it('gives stale and each not-assessed reason a fixed explanation', () => {
    expect(assessmentSentence({ tier: 'not_supported', assessment: 'stale', not_assessed_reason: null })).toMatch(/text changed/u)
    expect(
      assessmentSentence({ tier: 'not_supported', assessment: 'not_assessed', not_assessed_reason: 'not_commander_legal' }),
    ).toBe('This card is not supported: it is not legal in Commander, and engine coverage assesses only Commander-legal cards.')
    expect(assessmentSentence({ tier: 'not_supported', assessment: 'not_assessed', not_assessed_reason: 'not_in_seed' })).toMatch(
      /no entry for it/u,
    )
  })

  it('explains each unavailable reason, and offers a retry only after a failed snapshot build', () => {
    expect(unavailableCopy('manifest_version_mismatch').body).toMatch(/Rebuild the image/u)
    expect(unavailableCopy('manifest_missing').body).toMatch(/Catalog:SeedDirectory/u)
    expect(unavailableCopy('manifest_malformed').body).toMatch(/Catalog:SeedDirectory/u)
    expect(unavailableCopy('snapshot_failed').body).toMatch(/Try again later/u)
    expect(
      (['manifest_version_mismatch', 'manifest_missing', 'manifest_malformed', 'snapshot_failed'] as const).map(
        (reason) => unavailableCopy(reason).retry,
      ),
    ).toEqual([false, false, false, true])
  })

  it('builds the stable reason id from the face index and the zero-based position', () => {
    expect(reasonId(0, 0)).toBe('rules-support-face-0-reason-0')
    expect(reasonId(1, 3)).toBe('rules-support-face-1-reason-3')
  })

  it('writes rule numbers, or nothing when a blocker names none', () => {
    expect(rulesText(['702.19'])).toBe('Rule 702.19')
    expect(rulesText(['306', '606'])).toBe('Rules 306, 606')
    expect(rulesText([])).toBeNull()
  })
})
