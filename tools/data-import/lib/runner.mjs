// The real process runner. Steps receive it wrapped in guardRunner; tests pass a fake with
// the same three methods instead, so no test starts a process.
import { spawn } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { createWriteStream, openSync } from 'node:fs'

function childEnvironment() {
  const env = { ...process.env }
  for (const key of Object.keys(env)) {
    if (key.toUpperCase().startsWith('COMPOSE_')) {
      delete env[key]
    }
  }
  return env
}

function collect(stream) {
  const chunks = []
  stream?.on('data', (chunk) => chunks.push(chunk))
  return () => Buffer.concat(chunks).toString('utf8')
}

function exited(child) {
  return new Promise((resolve, reject) => {
    child.on('error', reject)
    child.on('close', (code, signal) => resolve(code ?? (signal ? 128 : 1)))
  })
}

export function createRunner({ cwd }) {
  return {
    /**
     * Runs one process to completion: `{ status, stdout, stderr }`. `input` is written to
     * stdin; `stdoutFile` receives stdout instead of memory (created new, mode 0600).
     */
    async exec(command, args, { input, stdoutFile } = {}) {
      // Opened before the process starts, so an existing file refuses the run instead of racing it.
      const fd = stdoutFile ? openSync(stdoutFile, 'wx', 0o600) : null
      const child = spawn(command, args, { cwd, env: childEnvironment(), stdio: ['pipe', 'pipe', 'pipe'] })
      const stderr = collect(child.stderr)
      let stdout = () => ''
      let fileDone = Promise.resolve()
      if (fd !== null) {
        const file = createWriteStream(null, { fd })
        fileDone = new Promise((resolve, reject) => {
          file.on('finish', resolve)
          file.on('error', reject)
        })
        child.stdout.pipe(file)
      } else {
        stdout = collect(child.stdout)
      }
      child.stdin.on('error', () => {})
      child.stdin.end(input ?? '')
      const status = await exited(child)
      await fileDone
      return { status, stdout: stdout(), stderr: stderr() }
    },

    /**
     * A long-lived psql session over stdin. `query(sql)` resolves with the statement's
     * output; the session ends on `close()` or on the first error.
     */
    openSession(command, args) {
      const child = spawn(command, args, { cwd, env: childEnvironment(), stdio: ['pipe', 'pipe', 'pipe'] })
      const stderr = collect(child.stderr)
      const done = exited(child)
      let buffer = ''
      let waiting = null
      child.stdout.setEncoding('utf8')
      child.stdout.on('data', (chunk) => {
        buffer += chunk
        if (waiting) {
          waiting.check()
        }
      })
      child.stdin.on('error', () => {})
      done.then((status) => waiting?.fail(new Error(`session ended (${status}): ${stderr().trim()}`)))
      return {
        query(sql) {
          const marker = `--end-${randomBytes(8).toString('hex')}--`
          return new Promise((resolve, reject) => {
            waiting = {
              check() {
                const at = buffer.indexOf(`${marker}\n`)
                if (at >= 0) {
                  const output = buffer.slice(0, at)
                  buffer = buffer.slice(at + marker.length + 1)
                  waiting = null
                  resolve(output)
                }
              },
              fail: (error) => {
                waiting = null
                reject(error)
              },
            }
            child.stdin.write(`${String(sql).trim().replace(/;$/, '')};\n\\echo ${marker}\n`)
          })
        },
        async close() {
          child.stdin.end()
          const status = await done
          return { status, stderr: stderr() }
        },
      }
    },

    /**
     * Runs a consumer and writes `parts` to its stdin in order: a string is written as is;
     * `{ command, args }` pipes that producer's stdout in. A producer failure stops the
     * stream before anything later (such as COMMIT) is written.
     */
    async stream(command, args, parts) {
      const consumer = spawn(command, args, { cwd, env: childEnvironment(), stdio: ['pipe', 'pipe', 'pipe'] })
      const stdout = collect(consumer.stdout)
      const stderr = collect(consumer.stderr)
      const done = exited(consumer)
      let consumerClosed = false
      let activeProducer = null
      consumer.stdin.on('error', () => {
        consumerClosed = true
        activeProducer?.kill()
      })
      done.then(() => {
        consumerClosed = true
        activeProducer?.kill()
      })
      const write = (text) =>
        new Promise((resolve) => {
          if (consumerClosed || consumer.stdin.write(text)) {
            resolve()
            return
          }
          consumer.stdin.once('drain', resolve)
          done.then(resolve)
        })
      let failure = null
      for (const part of parts) {
        if (consumerClosed) {
          break
        }
        if (typeof part === 'string') {
          await write(part)
          continue
        }
        const producer = spawn(part.command, part.args, { cwd, env: childEnvironment(), stdio: ['ignore', 'pipe', 'pipe'] })
        activeProducer = producer
        const producerError = collect(producer.stderr)
        producer.stdout.pipe(consumer.stdin, { end: false })
        const status = await exited(producer)
        activeProducer = null
        producer.stdout.unpipe(consumer.stdin)
        if (status !== 0) {
          failure = `${part.command} exited ${status}: ${producerError().trim()}`
          break
        }
      }
      if (failure) {
        // Closing stdin without COMMIT ends the session, and PostgreSQL rolls the transaction back.
        consumer.stdin.destroy()
      } else {
        consumer.stdin.end()
      }
      const status = await done
      return { status: failure ? status || 1 : status, stdout: stdout(), stderr: [failure, stderr()].filter(Boolean).join('\n') }
    },
  }
}
