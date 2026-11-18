// Record-mode summary for a target-only pass (Task 4.3's canonical read): statuses, totals, and
// the hosts of every URL the responses carry. Pure; unit-tested in parity.test.mjs.

/** Hosts of every absolute http(s) URL in `value`, keyed by the field that held it. */
export function collectUrlHosts(value, field = '', out = new Map()) {
  if (Array.isArray(value)) {
    for (const item of value) {
      collectUrlHosts(item, field, out)
    }
  } else if (value !== null && typeof value === 'object') {
    for (const [key, item] of Object.entries(value)) {
      collectUrlHosts(item, key, out)
    }
  } else if (typeof value === 'string' && /^https?:\/\//iu.test(value)) {
    let host
    try {
      host = new URL(value).host
    } catch {
      host = '(unparsable)'
    }
    const hosts = out.get(field) ?? new Set()
    hosts.add(host)
    out.set(field, hosts)
  }
  return out
}

/** Statuses, index totals, and URL hosts (image fields separated) across recorded results. */
export function recordSummary(entries, results) {
  const statuses = {}
  const totals = {}
  const hosts = new Map()
  for (const entry of entries) {
    const result = results[entry.id]
    statuses[entry.id] = result?.status ?? null
    if (entry.kind === 'index' && result?.body?.meta) {
      totals[entry.id] = {
        total_entries: result.body.meta.total_entries,
        total_pages: result.body.meta.total_pages,
        mode: result.body.meta.mode,
      }
    }
    if (result?.body !== undefined) {
      collectUrlHosts(result.body, '', hosts)
    }
  }
  const byField = Object.fromEntries([...hosts].sort(([a], [b]) => (a < b ? -1 : 1)).map(([field, set]) => [field, [...set].sort()]))
  const imageHosts = [
    ...new Set(
      Object.entries(byField)
        .filter(([field]) => /image|thumbnail|icon/iu.test(field) || /^(png|large|normal|small|art_crop|border_crop|svg_uri)$/u.test(field))
        .flatMap(([, list]) => list),
    ),
  ].sort()
  return { statuses, totals, imageHosts, hostsByField: byField }
}
