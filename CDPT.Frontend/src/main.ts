import { createApp } from 'vue';
import { createPinia } from 'pinia';
import App from './App.vue';
import router from './router';
import { vuetify } from './plugins/vuetify';
import { i18n } from './i18n';
import { installGlobalErrorLogging, installGlobalOperationLogging, logDebug, logOperation } from './logging';
import '@mdi/font/css/materialdesignicons.css';
import 'vuetify/styles';
import './styles/main.scss';

const app = createApp(App);

app.use(createPinia());
app.use(router);
app.use(vuetify);
app.use(i18n);

installGlobalErrorLogging(app);
installGlobalOperationLogging();
router.afterEach((to, from) => {
  logOperation('ui.navigation', { from: from.fullPath, to: to.fullPath });
  logDebug('navigation', { from: from.fullPath, to: to.fullPath });
});

app.mount('#app');
