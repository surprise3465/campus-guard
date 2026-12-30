import axios from 'axios'

// 云端 API 客户端骨架：仅配置实例与拦截器占位，不声明业务端点。
// 业务接口在页面阶段按模块拆分到 src/shared/api/*.ts，统一经此实例发出。
export const http = axios.create({
  baseURL: import.meta.env.VITE_API_BASE ?? '/api',
  timeout: 10_000,
})

// 拦截器占位：鉴权 token、统一错误处理、幂等 event_id 在此接入。
http.interceptors.request.use((cfg) => cfg)
http.interceptors.response.use((res) => res)
