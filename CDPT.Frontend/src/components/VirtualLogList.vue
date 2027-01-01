<template>
  <div ref="container" class="virtual-log-body" :style="{ height }" @scroll="onScroll">
    <div class="virtual-log-spacer" :style="{ height: `${totalHeight}px` }">
      <div
        v-for="row in visibleRows"
        :key="row.index"
        class="virtual-log-line"
        :class="`log-${row.item.level.toLowerCase()}`"
        :style="{ top: `${row.index * itemHeight}px`, height: `${itemHeight}px` }"
        :title="row.item.message"
      >
        <span class="log-time">{{ row.item.timestamp ?? row.item.time }}</span>
        <span class="log-level">{{ row.item.level }}</span>
        <span class="log-message">{{ row.item.message }}</span>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue';

export type VirtualLogLine = {
  level: string;
  message: string;
  timestamp?: string;
  time?: string;
};

const props = withDefaults(defineProps<{
  items: VirtualLogLine[];
  height?: string;
  itemHeight?: number;
}>(), {
  height: '170px',
  itemHeight: 20
});

const container = ref<HTMLElement | null>(null);
const scrollTop = ref(0);
const viewportHeight = ref(170);
const stickToBottom = ref(true);

const totalHeight = computed(() => props.items.length * props.itemHeight);
const visibleRows = computed(() => {
  const start = Math.max(0, Math.floor(scrollTop.value / props.itemHeight) - 5);
  const end = Math.min(props.items.length, start + Math.ceil(viewportHeight.value / props.itemHeight) + 10);
  return props.items.slice(start, end).map((item, offset) => ({ item, index: start + offset }));
});

function onScroll() {
  if (!container.value) return;
  scrollTop.value = container.value.scrollTop;
  stickToBottom.value = container.value.scrollTop + container.value.clientHeight >= container.value.scrollHeight - 4;
}

function scrollToBottom() {
  if (!container.value) return;
  container.value.scrollTop = container.value.scrollHeight;
  scrollTop.value = container.value.scrollTop;
}

watch(() => props.items.length, async () => {
  if (!stickToBottom.value) return;
  await nextTick();
  scrollToBottom();
});

onMounted(() => {
  if (container.value) viewportHeight.value = container.value.clientHeight;
  scrollToBottom();
});
</script>

<style scoped>
.virtual-log-body {
  position: relative;
  overflow: auto;
  background: #0b1220;
  color: #dbeafe;
  padding: 6px 10px;
  font-family: Consolas, 'Courier New', monospace;
  font-size: 12px;
  box-sizing: border-box;
}

.virtual-log-spacer {
  position: relative;
  min-height: 100%;
}

.virtual-log-line {
  position: absolute;
  left: 0;
  right: 0;
  display: flex;
  gap: 8px;
  align-items: center;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
  box-sizing: border-box;
}

.log-time {
  color: #7f93b5;
  min-width: 62px;
  flex: 0 0 62px;
}

.log-level {
  min-width: 70px;
  flex: 0 0 70px;
  font-weight: 700;
}

.log-message {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.log-warning .log-level { color: #fbbf24; }
.log-error .log-level { color: #fca5a5; }
.log-information .log-level { color: #86efac; }
.log-debug .log-level { color: #7dd3fc; }
.log-trace .log-level { color: #a5b4fc; }
</style>
