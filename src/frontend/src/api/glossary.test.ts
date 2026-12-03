import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  getMechanic,
  listMechanics,
  type GlossaryDetailResponse,
  type GlossaryListResponse,
  type GlossaryMechanicSummary,
} from './index'

const listUrl = '/app-api/rules/mtg/mechanics'
const detailUrl = '/app-api/rules/mtg/mechanics/:id'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

const rules = { state: 'available', rules_version: 'synthetic-1', effective_date: '2026-01-01', parser_version: 'structural-v2' } as const
const summary: GlossaryMechanicSummary = {
  id: 'glimmerstride',
  name: 'Glimmerstride',
  kind: 'keyword_ability',
  rule_number: '702.2',
  engine_status: 'not_implemented',
  parser_recognition: 'catalog_only',
  catalog_keywords: ['Glimmerstride'],
  coverage: { covered: 0, total: 3 },
  match: null,
}
const list: GlossaryListResponse = {
  data: [summary],
  meta: { total_entries: 1, rules, coverage: { state: 'available' } },
}
const detail: GlossaryDetailResponse = {
  data: {
    id: summary.id,
    name: summary.name,
    kind: summary.kind,
    rule_number: summary.rule_number,
    engine_status: summary.engine_status,
    parser_recognition: summary.parser_recognition,
    catalog_keywords: summary.catalog_keywords,
    coverage: summary.coverage,
    rules: [{ number: '702.2', depth: 0, text: 'Glimmerstride', examples: [] }],
    capabilities: [],
    examples: { catalog_state: 'available', total: 0, cards: [] },
  },
  meta: { rules, coverage: { state: 'available' } },
}

const server = setupServer()

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

function captureList(body: Record<string, unknown> = list): { params: () => URLSearchParams } {
  let params = new URLSearchParams('unset=1')
  server.use(
    http.get(listUrl, ({ request }) => {
      params = new URL(request.url).searchParams
      return HttpResponse.json(body)
    }),
  )
  return { params: () => params }
}

describe('glossary adapter', () => {
  it('lists mechanics and sends nothing for blank values', async () => {
    const captured = captureList()
    const outcome = await listMechanics({ q: '   ', kind: '', status: '' })
    expect(outcome).toEqual({ ok: true, data: list })
    expect([...captured.params().keys()]).toEqual([])
  })

  it('sends trimmed search text, the kind, and the status as engine_status', async () => {
    const captured = captureList()
    await listMechanics({ q: '  glimmer ', kind: 'keyword_action', status: 'no_capability_needed' })
    expect(Object.fromEntries(captured.params())).toEqual({ q: 'glimmer', kind: 'keyword_action', engine_status: 'no_capability_needed' })
    expect(captured.params().has('status')).toBe(false)
  })

  it('drops an unknown kind or status before sending', async () => {
    const captured = captureList()
    await listMechanics({ q: 'x', kind: 'ability_word', status: 'supported' })
    expect(Object.fromEntries(captured.params())).toEqual({ q: 'x' })
  })

  it('reads one mechanic by its identifier', async () => {
    let requested = ''
    server.use(
      http.get(detailUrl, ({ params }) => {
        requested = String(params['id'])
        return HttpResponse.json(detail)
      }),
    )
    expect(await getMechanic('glimmerstride')).toEqual({ ok: true, data: detail })
    expect(requested).toBe('glimmerstride')
  })

  it('classifies the mechanic-not-found Problem with its rules state', async () => {
    server.use(
      http.get(detailUrl, () =>
        HttpResponse.json(
          { type: 'urn:grimoire:problem:mechanic-not-found', title: 'Not found', status: 404, traceId, rulesState: 'no_ruleset' },
          { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    expect(await getMechanic('flying')).toEqual({
      ok: false,
      problem: { kind: 'mechanic-not-found', status: 404, title: 'Not found', traceId, rulesState: 'no_ruleset' },
    })
  })

  it('treats a success without the expected shape as unreadable', async () => {
    captureList({ data: 'nope', meta: {} })
    expect(await listMechanics()).toEqual({ ok: false, problem: { kind: 'unexpected', status: 200, title: null, traceId: null } })

    server.use(http.get(detailUrl, () => HttpResponse.json({ data: { name: 'x' }, meta: { rules } })))
    expect((await getMechanic('x')).ok).toBe(false)
    server.use(http.get(detailUrl, () => new HttpResponse('<!doctype html>', { headers: { 'Content-Type': 'text/html' } })))
    expect((await getMechanic('x')).ok).toBe(false)
  })
})
