import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { createApp } from 'vue'

import AppShell from '@/app/AppShell.vue'
import { appRouter } from '@/app/router'
import '@/app/styles.css'

const app = createApp(AppShell)
const queryClient = new QueryClient()

app.use(appRouter)
app.use(VueQueryPlugin, { queryClient })
app.mount('#app')
