import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    // The API runs on its own port; proxying keeps the browser same-origin (no CORS).
    proxy: { "/api": process.env.HIVEDESK_API_URL ?? "http://localhost:5177" },
  },
});
