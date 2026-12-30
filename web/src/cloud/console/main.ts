import { createApp } from 'vue'
import { createPinia } from 'pinia'
import ElementPlus from 'element-plus'
import 'element-plus/dist/index.css'
import App from './App.vue'
import './style.css'

// 管理台入口装配：浅色高密度。路由（事件 / 复核 / 设备 / 模型 / 统计）在页面阶段接入。
createApp(App).use(createPinia()).use(ElementPlus).mount('#app')
