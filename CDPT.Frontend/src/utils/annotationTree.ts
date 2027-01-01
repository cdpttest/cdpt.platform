import type { AuthoringAnnotationNode } from '@/types/authoring';

function childrenOf(node: AuthoringAnnotationNode): AuthoringAnnotationNode[] {
  return [
    ...(node.members ?? []),
    ...(node.forwarded ?? []),
    ...(node.enabledValue ? [node.enabledValue] : [])
  ];
}

/** Finds an annotation by the same path carried by the editor's write tracker. */
export function findAnnotationByPath(
  nodes: AuthoringAnnotationNode[] | null | undefined,
  path: string
): AuthoringAnnotationNode | null {
  if (!nodes?.length || !path) return null;
  for (const node of nodes) {
    if (node.name === path) return node;
    const prefix = `${node.name}.`;
    if (path.startsWith(prefix)) {
      const child = findAnnotationByPath(childrenOf(node), path.slice(prefix.length));
      if (child) return child;
    }
  }
  return null;
}

/** Reflects a locally staged resource choice without changing server options. */
export function markAnnotationChoice(node: AuthoringAnnotationNode, value: string): void {
  node.value = value;
  for (const option of node.options ?? []) {
    option.selected = option.value === value;
  }
}
