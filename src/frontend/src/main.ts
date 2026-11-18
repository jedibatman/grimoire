import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { createApp } from 'vue'
import { createWebHistory } from 'vue-router'

import AppShell from '@/app/AppShell.vue'
import { stripColdLoadLinkToken } from '@/app/linkTokens'
import { createAppRouter } from '@/app/router'
import '@/app/styles.css'
import { installTheme } from '@/shared/theme'

// A link token leaves the address bar before the history or the router reads the location.
stripColdLoadLinkToken()

// The head script already applied the stored theme; this keeps it current from here on.
installTheme()

// Failures are data outcomes with in-page actions, so the query layer never retries.
const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
const router = createAppRouter(createWebHistory('/'), queryClient)

const app = createApp(AppShell)
app.use(router)
app.use(VueQueryPlugin, { queryClient })
app.mount('#app')
