import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Mesmos caminhos do nginx da imagem: a tela só conhece /api/<serviço>.
const apiProxy = (target: string, prefix: string) => ({
  [prefix]: { target, changeOrigin: true, rewrite: (path: string) => path.slice(prefix.length) },
});

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5195,
    proxy: {
      ...apiProxy('http://localhost:5193', '/api/quality'),
      ...apiProxy('http://localhost:5191', '/api/admin'),
      ...apiProxy('http://localhost:5181', '/api/query'),
      ...apiProxy('http://localhost:5199', '/api/master'),
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['src/test/setup.ts'],
  },
});
