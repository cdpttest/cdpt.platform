<template>
  <span class="tree-guides" aria-hidden="true">
    <span
      v-for="level in depth"
      :key="`v-${level}`"
      class="tree-guide-vertical"
      :style="{
        left: `${8 + (level - 1) * 18}px`,
        top: first ? '50%' : '0',
        bottom: last ? '50%' : '0'
      }"
    />
  </span>
</template>

<script setup lang="ts">
defineProps<{ depth: number; first?: boolean; last?: boolean }>();
</script>

<style scoped>
.tree-guides {
  position: absolute;
  inset: 0;
  pointer-events: none;
  overflow: hidden;
}

.tree-guide-vertical {
  position: absolute;
  border-left: 1px dashed var(--tree-line, #b8c4d6);
  opacity: 0.85;
}
</style>
