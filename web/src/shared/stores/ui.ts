import { defineStore } from 'pinia'

// 占位 store：后续放主题、全局 UI 状态。骨架阶段仅证明 pinia 链路可用。
export const useUiStore = defineStore('ui', {
  state: () => ({ ready: false }),
  actions: {
    markReady() {
      this.ready = true
    },
  },
})
