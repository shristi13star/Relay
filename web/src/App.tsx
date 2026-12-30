import { useEffect, useState } from 'react'
import RunDetail from './RunDetail'

type Run = { id: string; name: string; status: string; startedAt: string }

export default function App() {
  const [runs, setRuns] = useState<Run[]>([])
  const [error, setError] = useState('')
  const [selected, setSelected] = useState('')

  useEffect(() => {
    async function load() {
      try {
        const res = await fetch('/api/v1/runs')
        if (!res.ok) throw new Error(`API returned ${res.status}`)
        setRuns(await res.json())
        setError('')
      } catch (e) {
        setError(String(e))
      }
    }
    load()
    const timer = setInterval(load, 2000)
    return () => clearInterval(timer)   // stop when the page closes
  }, [])

  return (
    <main>
      <h1>Relay</h1>
      {error && <p className="Failed">{error}</p>}

      {selected && (
        <RunDetail
          key={selected}
          runId={selected}
          running={runs.find(r => r.id === selected)?.status === 'Running'}
        />
      )}

      <table>
        <thead>
          <tr><th>Workflow</th><th>Status</th><th>Started</th></tr>
        </thead>
        <tbody>
          {runs.map(r => (
            <tr key={r.id} onClick={() => setSelected(r.id)}>
              <td>{r.name}</td>
              <td className={r.status}>{r.status}</td>
              <td>{new Date(r.startedAt).toLocaleString()}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </main>
  )
}