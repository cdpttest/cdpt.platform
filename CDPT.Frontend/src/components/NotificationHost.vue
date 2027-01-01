<template>
  <div class="notification-stack" aria-live="polite" aria-atomic="false">
    <transition-group name="notification">
      <v-alert
        v-for="item in notifications"
        :key="item.id"
        :type="item.kind"
        variant="flat"
        closable
        class="notification-item"
        :class="`notification-${item.kind}`"
        :style="notificationStyle(item.kind)"
        :data-notification-kind="item.kind"
        @click:close="dismissNotification(item.id)"
      >
        {{ item.message }}
      </v-alert>
    </transition-group>
  </div>
</template>

<script setup lang="ts">
import { useNotifications } from '@/notifications';

const { notifications, dismissNotification } = useNotifications();

const notificationColors = {
  info: { backgroundColor: '#4f7fa6', color: '#f8fbff', borderLeft: '4px solid #2f5d80' },
  warning: { backgroundColor: '#a16207', color: '#fffaf0', borderLeft: '4px solid #d97706' },
  error: { backgroundColor: '#b43b3b', color: '#fff5f5', borderLeft: '4px solid #dc2626' }
} as const;

function notificationStyle(kind: keyof typeof notificationColors) {
  return notificationColors[kind];
}
</script>

<style scoped>
.notification-stack {
  position: fixed;
  top: 52px;
  left: 0;
  right: 0;
  z-index: 3000;
  display: flex;
  flex-direction: column;
  gap: 4px;
  width: 100%;
  padding: 0;
  pointer-events: none;
}

.notification-item {
  width: 100%;
  border-radius: 0;
  pointer-events: auto;
  opacity: 1 !important;
  box-shadow: 0 8px 24px rgba(15, 42, 78, .28);
}

.notification-info {
  background: #4f7fa6 !important;
  color: #f8fbff !important;
  border-left: 4px solid #2f5d80;
}

.notification-warning {
  background: #a16207 !important;
  color: #fffaf0 !important;
  border-left: 4px solid #d97706;
}

.notification-error {
  background: #b43b3b !important;
  color: #fff5f5 !important;
  border-left: 4px solid #dc2626;
}

.notification-item :deep(.v-alert__close),
.notification-item :deep(.v-alert__prepend),
.notification-item :deep(.v-alert__content) {
  color: inherit !important;
  opacity: 1 !important;
}

.notification-enter-active,
.notification-leave-active {
  transition: opacity .25s ease, transform .25s ease;
}

.notification-enter-from,
.notification-leave-to {
  opacity: 0;
  transform: translateY(-8px);
}
</style>
