<script setup lang="ts">
import { useUiStore } from '@shared/stores'
const ui = useUiStore()
// 占位：证明 screen 入口 + pinia + @shared 别名挂载成功。
// 业务组件（轮播 / 告警弹窗打断 / 地图热点脉冲 / KPI 条）后续替换。
</script>

<template>
  <main class="screen-root">
    <h1>CampusGuard · 指挥大屏 /screen</h1>
    <p>骨架占位 — 入口挂载成功。pinia store ready = {{ ui.ready }}</p>
  </main>
</template>
