import type { Component } from 'vue';
import type { AuthoringAnnotationNode } from '@/types/authoring';

/**
 * Extension point for plugin-defined Annotation implementations. OpenTAP's public
 * interfaces are handled by AnnotationEditor directly; a third-party annotation that
 * needs a dedicated control can register a renderer by its public type name.
 */
export type AnnotationCustomUpdate = {
  member: string;
  value: string | null;
  operation?: string | null;
  index?: number | null;
  column?: string | null;
  menuIndex?: number | null;
};

const renderers = new Map<string, Component>();

export function registerAnnotationRenderer(typeName: string, component: Component): void {
  renderers.set(typeName, component);
}

export function resolveAnnotationRenderer(typeName: string | null | undefined): Component | undefined {
  return typeName ? renderers.get(typeName) : undefined;
}

export type { AuthoringAnnotationNode };
