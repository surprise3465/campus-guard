import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import { resolve } from 'node:path'

// 多入口 MPA：screen（指挥大屏）/ console（管理台）/ edge（边缘本地屏）
// 报告 §10.4 定稿；ECharts / Leaflet / vue-router 在页面阶段接入并在各自 main.ts 注册。
export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: { '@shared': resolve(__dirname, 'src/shared') },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://127.0.0.1:8080', changeOrigin: true },
      // SignalR 实时通知：必须开 ws
      '/hubs': { target: 'http://127.0.0.1:8080', changeOrigin: true, ws: true },
      // 事件快照静态文件
      '/uploads': { target: 'http://127.0.0.1:8080', changeOrigin: true },
    },
  },
  build: {
    rollupOptions: {
      input: {
        screen: resolve(__dirname, 'screen.html'),
        console: resolve(__dirname, 'console.html'),
        edge: resolve(__dirname, 'edge.html'),
      },
    },
  },
})
