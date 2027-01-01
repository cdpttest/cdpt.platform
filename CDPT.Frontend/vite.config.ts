import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import { execSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { fileURLToPath, URL } from 'node:url';

const projectRoot = fileURLToPath(new URL('.', import.meta.url));
const packageVersion = JSON.parse(
  readFileSync(fileURLToPath(new URL('./package.json', import.meta.url)), 'utf8')
).version as string;

function resolveGitCommit() {
  if (process.env.CDPT_GIT_COMMIT) return process.env.CDPT_GIT_COMMIT.trim();
  try {
    return execSync('git rev-parse --short HEAD', {
      cwd: projectRoot,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore']
    }).trim();
  } catch {
    return 'unknown';
  }
}

export default defineConfig({
  define: {
    __APP_VERSION__: JSON.stringify(packageVersion),
    __GIT_COMMIT__: JSON.stringify(resolveGitCommit())
  },
  plugins: [vue()],
  server: {
    port: 5173,
    proxy: {
      '/execution-api': {
        target: process.env.CDPT_EXECUTION_API || 'http://127.0.0.1:5215',
        changeOrigin: true,
        ws: true,
        rewrite: (path) => path.replace(/^\/execution-api/, '')
      },
      '/authoring-api': {
        target: process.env.CDPT_AUTHORING_API || 'http://127.0.0.1:5225',
        changeOrigin: true,
        ws: true,
        rewrite: (path) => path.replace(/^\/authoring-api/, '')
      }
    }
  },
  resolve: {
    extensions: ['.ts', '.tsx', '.mjs', '.js', '.jsx', '.json'],
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url))
    }
  }
});
