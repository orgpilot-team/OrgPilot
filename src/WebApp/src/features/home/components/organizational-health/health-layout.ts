import type { OrganizationalHealthNodeData as HealthNode } from './OrganizationalHealthNode'

type Point = {
  node: HealthNode
  parent?: Point
  size: number
  x: number
  y: number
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
  const center = { node: root, size: 194, x: 0, y: 0, radius: 0 }
  const points: Point[] = [center]
  const count = tree.children.length
  const sector = turn / Math.max(1, count)
  const firstAngle = count <= 2 ? 0 : -Math.PI / 2 + (count % 2 === 0 ? sector / 2 : 0)

  function place(branch: Branch, parent: Point, angle: number, step: number) {
    const size = parent === center ? 150 : 126
    // Keep at least 30px between adjacent circles, even on densely populated rings.
    const chordRadius = (size + 30) / (2 * Math.sin(Math.min(step, Math.PI) / 2))
    const radius = Math.max(parent.radius + (parent.size + size) / 2 + 30, chordRadius)
    const point = { node: branch.node, parent, size, radius,
      x: Math.cos(angle) * radius, y: Math.sin(angle) * radius }
    points.push(point)

    // Center each fan on its parent. A single branch must never wrap behind the root.
    const spacing = parent === center ? Math.min(sector, turn / 3) / branch.slots : step
    let start = angle - branch.slots * spacing / 2
    for (const child of branch.children) {
      place(child, point, start + child.slots * spacing / 2, spacing)
      start += child.slots * spacing
    }
  }

  tree.children.forEach((branch, index) => place(branch, center, firstAngle + index * sector, sector))
  const extent = (axis: 'x' | 'y') => Math.max(...points.map(p => Math.abs(p[axis]) + p.size / 2 + 24))
  return { points, width: 2 * extent('x'), height: 2 * extent('y') }
}

export function connection(point: Point, parent: Point) {
  return `M${parent.x} ${parent.y} L${point.x} ${point.y}`
}
