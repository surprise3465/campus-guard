<script setup lang="ts">
import { useUiStore } from '@shared/stores'
const ui = useUiStore()
// 占位：证明 console 入口 + Element Plus + pinia 挂载成功。
</script>

<template>
  <main class="console-root">
    <h1>CampusGuard · 管理台 /console</h1>
    <el-tag type="success">Element Plus 已注册</el-tag>
    <p>骨架占位 — 入口挂载成功。pinia store ready = {{ ui.ready }}</p>
  </main>
</template>
