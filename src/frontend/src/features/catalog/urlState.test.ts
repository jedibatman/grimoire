import { describe, expect, it } from 'vitest'

import targetDocument from '../../../../backend/Grimoire.Server/openapi/grimoire-target.json?raw'

import { isCanonicalCatalogQuery, maxCatalogPage, parseCatalogQuery, toCatalogQuery } from './urlState'

interface ParameterShape {
  name?: unknown
  in?: unknown
  schema?: { maximum?: unknown }
}

describe('catalog URL state', () => {
  it('omits defaults when serializing', () => {
    expect(toCatalogQuery({ q: '', page: 1 })).toEqual({})
    expect(toCatalogQuery({ q: '   ', page: 1 })).toEqual({})
    expect(toCatalogQuery({ q: ' bolt ', page: 1 })).toEqual({ q: 'bolt' })
    expect(toCatalogQuery({ q: '', page: 4 })).toEqual({ page: '4' })
  })

  it('round-trips state through the URL query', () => {
    for (const state of [
      { q: '', page: 1 },
      { q: 'bolt', page: 1 },
      { q: 'fire // ice', page: 12 },
    ]) {
      const query = toCatalogQuery(state) as Record<string, string>
      expect(parseCatalogQuery(query)).toEqual(state)
      expect(isCanonicalCatalogQuery(query)).toBe(true)
    }
  })

  it('reconstructs defaults from missing, blank, repeated, or malformed values', () => {
    expect(parseCatalogQuery({})).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ q: '  ', page: '1' })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ q: ['bolt', 'ice'], page: ['2', '3'] })).toEqual({ q: 'bolt', page: 2 })
    expect(parseCatalogQuery({ page: 'abc' })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ page: '0' })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ page: '-2' })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ page: '2.5' })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ page: '99999999999999999999' })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ q: null })).toEqual({ q: '', page: 1 })
    expect(parseCatalogQuery({ page: '107374182' })).toEqual({ q: '', page: 107374182 })
    expect(parseCatalogQuery({ page: '107374183' })).toEqual({ q: '', page: 1 })
  })

  it('flags non-canonical queries', () => {
    expect(isCanonicalCatalogQuery({})).toBe(true)
    expect(isCanonicalCatalogQuery({ page: '1' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: '' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: ' bolt' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: 'bolt', utm: 'x' })).toBe(false)
    expect(isCanonicalCatalogQuery({ q: ['bolt'] })).toBe(false)
  })

  it('keeps the page cap equal to the OpenAPI page maximum', () => {
    const document = JSON.parse(targetDocument) as {
      paths: Record<string, { get?: { parameters?: ParameterShape[] } }>
    }
    const parameters = document.paths['/app-api/bootstrap/catalog/cards']?.get?.parameters ?? []
    const pageParameter = parameters.find((parameter) => parameter.name === 'page' && parameter.in === 'query')

    expect(pageParameter?.schema?.maximum).toBe(maxCatalogPage)
  })
})
