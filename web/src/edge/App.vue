<script setup lang="ts">
import { useUiStore } from '@shared/stores'
const ui = useUiStore()
// 占位：证明 edge 入口挂载成功。后续展示节点健康 / 本地告警 / 离线队列计数 / 单路预览。
</script>

<template>
  <main class="edge-root">
    <h1>CampusGuard · 边缘节点 /</h1>
    <p>骨架占位 — 入口挂载成功（纯本地，断网可用）。pinia store ready = {{ ui.ready }}</p>
  </main>
</template>
