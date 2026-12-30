import { ReactFlow, Position } from '@xyflow/react'
import '@xyflow/react/dist/style.css'

export type GraphTask = { id: string; taskKey: string; status: string; dependsOn: string[] }

const colors: Record<string, string> = {
  Succeeded: '#166534', Failed: '#991b1b', Running: '#1e40af',
  RetryWait: '#92400e', Ready: '#155e75',
}

export default function Graph({ tasks, onSelect }:
  { tasks: GraphTask[]; onSelect: (id: string) => void }) {
  const byKey = new Map(tasks.map(t => [t.taskKey, t]))

  // column = longest chain of parents before this task
  const depth = (key: string): number =>
    Math.max(0, ...byKey.get(key)!.dependsOn.map(p => depth(p) + 1))

  const rows: Record<number, number> = {}
  const nodes = tasks.map(t => {
    const x = depth(t.taskKey)
    const y = (rows[x] = (rows[x] ?? -1) + 1)
    return {
      id: t.taskKey,
      position: { x: x * 200, y: y * 80 },
      data: { label: t.taskKey },
      width: 120, height: 40,
      sourcePosition: Position.Right, targetPosition: Position.Left,
      style: { background: colors[t.status] ?? '#374151', color: '#fff' },
    }
  })

  const edges = tasks.flatMap(t => t.dependsOn.map(p =>
    ({ id: `${p}-${t.taskKey}`, source: p, target: t.taskKey })))

  return (
    <div style={{ height: 260, border: '1px solid #333' }}>
      <ReactFlow nodes={nodes} edges={edges} fitView
        onNodeClick={(_, n) => onSelect(byKey.get(n.id)!.id)} />
    </div>
  )
}