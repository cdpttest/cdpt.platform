import { createVuetify } from 'vuetify';
import * as components from 'vuetify/components';
import * as directives from 'vuetify/directives';

export const vuetify = createVuetify({
  components,
  directives,
  theme: {
    defaultTheme: 'cdpt-blue',
    themes: {
      'cdpt-blue': {
        dark: false,
        colors: {
          background: '#f1f5fb',
          surface: '#ffffff',
          primary: '#4682B4',
          secondary: '#6f9fc4',
          success: '#16a34a',
          warning: '#b7791f',
          error: '#c24141',
          info: '#3b82a8'
        }
      },
      industrial: {
        dark: false,
        colors: {
          background: '#f3f4f6',
          surface: '#ffffff',
          primary: '#64748b',
          secondary: '#94a3b8',
          success: '#15803d',
          warning: '#b45309',
          error: '#b91c1c',
          info: '#0369a1'
        }
      },
      fresh: {
        dark: false,
        colors: {
          background: '#f7fdff',
          surface: '#ffffff',
          primary: '#87CEEB',
          secondary: '#B7E3F3',
          success: '#34a88a',
          warning: '#d99155',
          error: '#d87878',
          info: '#8ECFDF'
        }
      },
      orange: {
        dark: false,
        colors: {
          background: '#fffaf5',
          surface: '#ffffff',
          primary: '#FF9A75',
          secondary: '#FFC2AD',
          success: '#4b9b72',
          warning: '#d98a51',
          error: '#cf7a6e',
          info: '#d6a98f'
        }
      },
      dark: {
        dark: true,
        colors: {
          background: '#0f172a',
          surface: '#111827',
          primary: '#60a5fa',
          secondary: '#a78bfa',
          success: '#22c55e',
          warning: '#fbbf24',
          error: '#f87171'
        }
      }
    }
  }
});
