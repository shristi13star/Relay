import { useEffect, useState } from 'react'
import Graph from './Graph'
type Task = { id: string; taskKey: string; status: string; attemptCount: number; dependsOn: string[] }
type Attempt = { attemptNumber: number; error: string | null; finishedAt: string | null }

function usePoll<T>(url: string) {
  const [data, setData] = useState<T[]>([])
  useEffect(() => {
    async function load() {
      const res = await fetch(url)
      if (res.ok) setData(await res.json())
    }
    load()
    const timer = setInterval(load, 2000)
    return () => clearInterval(timer)
  }, [url])
  return data
}

async function post(url: string) {
  const res = await fetch(url, { method: 'POST' })
  if (!res.ok) alert(`Request failed: ${res.status}`)
}

function Attempts({ taskId }: { taskId: string }) {
  const attempts = usePoll<Attempt>(`/api/v1/tasks/${taskId}/attempts`)
  return (
    <ul>
      {attempts.map(a => (
        <li key={a.attemptNumber}>
          Attempt {a.attemptNumber}: {a.error ?? (a.finishedAt ? 'OK' : 'running')}
        </li>
      ))}
    </ul>
  )
}

export default function RunDetail({ runId, running }: { runId: string; running: boolean }) {
  const tasks = usePoll<Task>(`/api/v1/runs/${runId}/tasks`)
  const [taskId, setTaskId] = useState('')

  return (
    <section>
      <h2>Tasks</h2>
      {running && (
        <button onClick={() => post(`/api/v1/runs/${runId}/cancel`)}>Cancel run</button>
      )}
      {tasks.length > 0 && <Graph tasks={tasks} onSelect={setTaskId} />}
      <table>
        <tbody>
          {tasks.map(t => (
            <tr key={t.id} onClick={() => setTaskId(t.id)}>
              <td>{t.taskKey}</td>
              <td className={t.status}>{t.status}</td>
              <td>{t.attemptCount} attempt(s)</td>
              <td>
                {t.status === 'Failed' && (
                  <button onClick={() => post(`/api/v1/tasks/${t.id}/retry`)}>Retry</button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {taskId && <Attempts key={taskId} taskId={taskId} />}
    </section>
  )
}