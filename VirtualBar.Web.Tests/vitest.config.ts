import { fileURLToPath } from 'node:url'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react()],
  resolve: {
    // Same alias as the app's vite.config.ts, so tests import the code under test exactly as the app does.
    alias: {
      '@': fileURLToPath(new URL('../VirtualBar.Web/src', import.meta.url)),
    },
  },
  test: {
    environment: 'jsdom',
    include: ['unit/**/*.test.{ts,tsx}'],
    setupFiles: ['./unit/setup.ts'],
    mockReset: true,
    restoreMocks: true,
    // CI runs the suite about three times faster than a busy development machine, and its slowest test takes about
    // 1 s. There a test that grows past 3 s fails at once, by name; elsewhere it keeps Vitest's default 5 s, so a slow
    // machine does not fail at random under a full run (#140).
    testTimeout: process.env.CI ? 3_000 : 5_000,
  },
})
