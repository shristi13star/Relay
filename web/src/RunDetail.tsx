import { useEffect, useState } from 'react'

type Task = { id: string; taskKey: string; status: string; attemptCount: number }
type Attempt = { attemptNumber: number; startedAt: string; finishedAt: string | null; error: string | null }

// fetch a list now, then every 2 seconds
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

export default function RunDetail({ runId }: { runId: string }) {
  const tasks = usePoll<Task>(`/api/v1/runs/${runId}/tasks`)
  const [taskId, setTaskId] = useState('')

  return (
    <section>
      <h2>Tasks</h2>
      <table>
        <tbody>
          {tasks.map(t => (
            <tr key={t.id} onClick={() => setTaskId(t.id)}>
              <td>{t.taskKey}</td>
              <td className={t.status}>{t.status}</td>
              <td>{t.attemptCount} attempt(s)</td>
            </tr>
          ))}
        </tbody>
      </table>
      {taskId && <Attempts key={taskId} taskId={taskId} />}
    </section>
  )
}