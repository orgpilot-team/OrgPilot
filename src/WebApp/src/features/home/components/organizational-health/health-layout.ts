import type { OrganizationalHealthNodeData as HealthNode } from './OrganizationalHealthNode'

type Point = {
  node: HealthNode
  parent?: Point
  size: number
  x: number
  y: number
  angle: number
  radius: number
}

const turn = 2 * Math.PI

// Reserve a contiguous arc for each subtree. Readings and response order never affect geometry.
function subtree(node: HealthNode) {
  const children: Branch[] = [...(node.children ?? [])]
    .sort((a, b) => a.id.localeCompare(b.id, 'en'))
    .map(subtree)
  return { node, children, slots: children.reduce((sum, child) => sum + child.slots, 0) || 1 }
}

type Branch = { node: HealthNode; children: Branch[]; slots: number }

export function layoutHealth(root: HealthNode) {
  const tree = subtree(root)
  const points: Point[] = []
  const step = turn / tree.slots
  // Keep a gap at each vertical pole on even orbits. Give the widest branches horizontal space.
  const firstAngle = tree.slots % 2 === 0 ? -Math.PI / 2 + step / 2 : 0

  function place(branch: Branch, start: number, depth: number, parent?: Point) {
    const size = depth === 0 ? 194 : depth === 1 ? 150 : 126
    const angle = start + branch.slots * step / 2
    // Bound the shortest chord on each orbit and the gap between adjacent orbits.
    const chordRadius = tree.slots > 1 ? (size + 30) / (2 * Math.sin(step / 2)) : 0
    const radius = parent ? Math.max(parent.radius + (parent.size + size) / 2 + 36, chordRadius) : 0
    const point = { node: branch.node, parent, size, angle, radius,
      x: radius ? Math.cos(angle) * radius : 0, y: radius ? Math.sin(angle) * radius : 0 }
    points.push(point)
    for (const child of branch.children) {
      place(child, start, depth + 1, point)
      start += child.slots * step
    }
  }

  place(tree, firstAngle - step / 2, 0)
  const extent = (axis: 'x' | 'y') => Math.max(...points.map(p => Math.abs(p[axis]) + p.size / 2 + 24))
  return { points, width: 2 * extent('x'), height: 2 * extent('y') }
}

export function connection(point: Point, parent: Point) {
  const middle = (parent.radius + point.radius) / 2
  const from = parent.radius ? parent.angle : point.angle - 0.32
  return `M${parent.x} ${parent.y} C${middle * Math.cos(from)} ${middle * Math.sin(from)} ` +
    `${middle * Math.cos(point.angle)} ${middle * Math.sin(point.angle)} ${point.x} ${point.y}`
}
