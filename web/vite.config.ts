import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import { resolve } from 'node:path'

// 多入口 MPA：screen（指挥大屏）/ console（管理台）/ edge（边缘本地屏）
const proxy = {
  '/api': { target: 'http://127.0.0.1:8080', changeOrigin: true },
  // SignalR 实时通知：必须开 ws
  '/hubs': { target: 'http://127.0.0.1:8080', changeOrigin: true, ws: true },
  // 事件快照静态文件
  '/uploads': { target: 'http://127.0.0.1:8080', changeOrigin: true },
}

export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: { '@shared': resolve(__dirname, 'src/shared') },
  },
  server: {
    port: 5173,
    proxy,
  },
  preview: {
    host: '0.0.0.0',
    port: 4173,
    proxy,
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
