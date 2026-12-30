import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import './style.css'

// 边缘本地屏入口：纯本地资源、断网可用，由 edge-agent 本机托管（http://127.0.0.1:8000/）。
createApp(App).use(createPinia()).mount('#app')
