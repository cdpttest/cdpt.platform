import { createRouter, createWebHistory } from 'vue-router';
import { appConfig } from '@/config';

const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/',
      redirect: appConfig.defaultRoute
    },
    {
      path: '/execution',
      name: 'execution',
      component: () => import('@/views/ExecutionView.vue')
    },
    {
      path: '/development',
      name: 'development',
      component: () => import('@/views/DevelopmentView.vue')
    },
    {
      path: '/tapplan-editor',
      redirect: '/development'
    }
  ]
});

router.beforeEach((to) => {
  if (to.name === 'development' && !appConfig.developmentEnabled) {
    return { name: 'execution' };
  }
  if (to.name === 'execution' && !appConfig.executionEnabled) {
    return { name: 'development' };
  }
  return true;
});

export default router;
