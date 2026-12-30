import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import './style.css'

// 大屏入口装配：深色、1080p 栅格。ECharts / Leaflet 地图在页面阶段接入并在此注册。
createApp(App).use(createPinia()).mount('#app')
