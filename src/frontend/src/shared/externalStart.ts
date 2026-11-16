import { onBeforeUnmount, onMounted } from 'vue'

import { antiforgeryFormField, forgetAntiforgeryToken } from '@/api'

/**
 * Submits an external sign-in or link start: a top-level form post to the form's own
 * `/auth/{slug}` action (built with `externalStartAction`), never a fetch, because the server
 * answers with a redirect to the provider.
 *
 * The antiforgery token (`__RequestVerificationToken`) is fetched only now, when the user asks to
 * start, so anonymous browsing sets no cookie. It and any extra `fields` ride in hidden inputs that exist only for the
 * submission and are removed right after it, so a page restored from the back-forward cache
 * holds none of them.
 *
 * The server answers every start with a redirect: to the provider, or, when it refuses the start,
 * a `303` to a fixed page whose `reason` that page shows. So nothing here reads a response.
 *
 * Resolves false, submitting nothing, when no token could be fetched (including a network
 * failure) or the form left the page while it loaded. It never rejects.
 */
export async function submitExternalStart(
  form: HTMLFormElement,
  fields: Readonly<Record<string, string>> = {},
): Promise<boolean> {
  // A fresh token, bound to whoever the server sees now: anonymous for a sign-in start, the
  // session user for a link start. A token cached before the session changed would be refused,
  // and a form post cannot retry.
  forgetAntiforgeryToken()
  let token: Awaited<ReturnType<typeof antiforgeryFormField>>
  try {
    token = await antiforgeryFormField()
  } catch {
    // The token fetch never got a response (offline, connection refused): the same as no token.
    return false
  }
  if (token === null || !form.isConnected) {
    return false
  }
  const inputs = [[token.name, token.value] as const, ...Object.entries(fields)].map(([name, value]) => {
    const input = document.createElement('input')
    input.type = 'hidden'
    input.name = name
    input.value = value
    return input
  })
  form.append(...inputs)
  try {
    // The prototype method, so a control named `submit` can never shadow it.
    HTMLFormElement.prototype.submit.call(form)
  } finally {
    for (const input of inputs) {
      input.remove()
    }
  }
  return true
}

/**
 * Runs `reset` when this page comes back from the back-forward cache, such as after Back from
 * the provider, so a start that left the page busy can be made again.
 */
export function onRestoredFromCache(reset: () => void): void {
  const listener = (event: PageTransitionEvent) => {
    if (event.persisted) {
      reset()
    }
  }
  onMounted(() => window.addEventListener('pageshow', listener))
  onBeforeUnmount(() => window.removeEventListener('pageshow', listener))
}
