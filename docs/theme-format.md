# 主题包格式 v1

应用扫描旁边 `themes` 目录的直接子文件夹。一套主题对应一个目录和一个 `theme.json`。文件必须全部存在于本主题目录内，不支持绝对路径、向上跳转或链接到主题目录之外。

目录示例：

```text
themes/blue-maid/
  theme.json
  previews/Arrow-00.png
  previews/Wait-00.png ... Wait-03.png
  32/Arrow.cur ... Wait.ani
  48/Arrow.cur ... Wait.ani
  64/Arrow.cur ... Wait.ani
```

每个预览为透明 64×64 PNG。实际 CUR/ANI 位于对应尺寸目录，`{size}` 在应用时替换为选择的尺寸。

```json
{
  "id": "blue-maid",
  "name": "蓝发女仆",
  "version": "1.0.0",
  "description": "蓝色像素女仆，17 种光标状态",
  "defaultSize": 48,
  "sizes": [32, 48, 64],
  "roles": [
    {
      "key": "Arrow",
      "label": "普通选择",
      "file": "{size}/Arrow.cur",
      "previewFrames": ["previews/Arrow-00.png"],
      "frameDurationsMs": [200]
    }
  ]
}
```

示例仅展示单个角色的字段，真正的完整包必须恰好包含以下 17 个 key，且不得重复：

| key | 状态 | 格式 |
|---|---|---|
| Arrow | 普通选择 | CUR |
| IBeam | 文本选择 | CUR |
| Hand | 链接选择 | CUR |
| Help | 帮助选择 | CUR |
| No | 不可用 | CUR |
| Crosshair | 精确选择 | CUR |
| NWPen | 手写 | CUR |
| SizeAll | 移动 | CUR |
| SizeWE | 水平调整 | CUR |
| SizeNS | 垂直调整 | CUR |
| SizeNWSE | 对角调整：西北／东南 | CUR |
| SizeNESW | 对角调整：东北／西南 | CUR |
| UpArrow | 候选选择 | CUR |
| Pin | 位置选择 | CUR |
| Person | 人员选择 | CUR |
| Wait | 等待 | ANI |
| AppStarting | 后台运行 | ANI |

静态状态一个 previewFrames 条目；动画状态使用四个条目，frameDurationsMs 一一对应。ANI 的实际帧序列和播放速度也应与预览相符。所有动画帧必须采用一致画布和热点，避免光标抖动。

制作新主题时，先给目录和 id 起一个新的名字，避免覆盖已有主题。复制完整目录后，在程序中刷新列表；只有通过校验的主题才能应用。
