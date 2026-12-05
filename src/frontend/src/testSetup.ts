import { afterEach } from 'vitest'

import { clearNotices } from '@/shared/notices'

// Notices are module state that outlives a view, so one left showing would leak into the next
// test. Clearing here covers every test file, including ones added later.
afterEach(clearNotices)
