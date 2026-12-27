import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [react()],
  // the api has no cors setup, so the browser must see one origin
  server: { proxy: { '/api': process.env.API_URL ?? 'http://localhost:5119' } },
});
