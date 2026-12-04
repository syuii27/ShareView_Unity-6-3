# 帧率

头显里渲染帧率的开销来源、测量与判读。已测的数字见 docs/replay-timing.md 与 docs/observer-logs.md，掉帧的后果、刷新率与外部做法见 docs/frame-rate-evidence.md。

## 开销来源
- 眼缓冲：Single Pass Instanced。URP 资产 Performance URP Config 的 renderScale 为 1.642，URP 每帧把它设给 XR 显示。编辑器 Play 刚开始时每眼 3392×3744（套用了 1.642），几秒内重建为 2064×2272，此后改成 0.5、1.0 尺寸与 GPU 时间都不变；exe 里是否一样看 FrameLog 表头。基础尺寸由 Link 的渲染分辨率与 Debug Tool 的像素密度覆盖决定。
- 编辑器实测（docs/frame-editor-baseline.md）：NoMask 回放中 app GPU 中位约 4.6 ms、GPU 占用约 54%，有余量；丢帧来自主线程尖峰。
- Sub Camera：NoMask 与 StarLine 不显示它的输出，它仍每帧渲染 2048×2048 的 Render_tex，开着阴影与后处理，每帧警告缺深度缓冲。PaRot 与提示用它的旋转，多余的只是 Camera 组件。编辑器未回放、头显放桌上（中途熄屏一次）时各约 5 秒一次：关掉它，FrameTimingManager 的 GPU 时间中位由 4.9 至 6.6 ms 降到 1.4 ms。旧构建里关掉它的一次 NoMask 为 69.1 fps。
- 阴影：启用的 13 盏实时灯都投阴影，1 盏平行光，主房间与 SubRoom 各 4 盏聚光、2 盏点光（每盏 6 面）；附加光阴影图集 1024 放不下而降分辨率；主光阴影 2048、距离 105 m；每台相机各算一次。
- 全屏拷贝：资产要求深度与不透明纹理，两台相机开着后处理；项目里没有着色器读这两张纹理，唯一的 Volume 在回放中禁用（读文件所得）。
- 其他：MSAA、HDR 关；D3D11，graphics jobs 关；30 个箱子带非运动学刚体，物理 50 Hz；StarLine 每帧重建一个世界空间 Canvas 的网格。
- 显示：本机显示器接核显（100 Hz），RTX 3060 不接显示器；exe 的镜像窗口按 Microsoft 的混合系统说明要跨显卡复制（推断）。
- 环境：Link 72 Hz、渲染分辨率 4128×2208；Debug Tool 中 ASW 关，像素密度覆盖、编码分辨率与码率为 0（自动）。本机驱动 32.0.16.2114，Link 应用提示它会使 Link 卡顿、建议回退到 591.86 或更早；上次 12 人实验时未装此驱动，帧率问题同样存在。实验电脑不是本机，显卡同为 RTX 3060，经 Air Link。

## 验收
每段回放：运行时统计的掉帧为 0，每步正好 6 帧，app GPU 时间的 99% 分位不超过 11 ms（72 Hz 每帧 13.9 ms 的 80%）。两条件各轮都达标即视为帧率一致。最终验收在实验电脑上经 Air Link 做。

## 判读
Development Build 连 Profiler，XR.WaitForGPU 超出预算为 GPU 瓶颈，帧长而它短为 CPU 瓶颈；compositor 掉帧多于 app 指向合成、编码或 Link。测量工具与 FrameLog 的列见 docs/frame-measure.md。
