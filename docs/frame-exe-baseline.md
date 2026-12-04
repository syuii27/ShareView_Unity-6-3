# exe 戴头显的帧时基线

条件：发布版 exe（非 Development），编辑器与 OculusMirror 关，镜像窗口开，显示器接核显；Quest 3 经 Link 72 Hz，Link 与 Debug Tool 设置未改（本次未另查）；戴头显。录制 1 完整段（3776 步，12FPS，约 315 秒），NoMask、StarLine 各一次，FrameLog 开。整段用 Tools/frame-capture.ps1 录 telemetry 与 nvidia-smi，用 Tools/frame-report.py 统计，规则见 docs/frame-measure.md。

| 条件 | 丢帧 | 最后 720 步丢帧 | app GPU 中位 / 99% 分位 | 归 GPU / CPU 侧 |
|---|---|---|---|---|
| NoMask | 2263（9.99%） | 434（10.06%） | 13.68 / 17.57 ms | 2174 / 89 |
| StarLine | 2423（10.70%） | 468（10.85%） | 13.78 / 17.74 ms | 2346 / 77 |

编辑器同一段（docs/frame-editor-baseline.md）：丢帧 13 至 55（0.30% 至 1.27%），app GPU 中位约 4.6 ms，全部归 CPU 侧。

- 每眼 3392×3744，开始到保存不变，即 URP renderScale 1.642 生效；像素为编辑器 2064×2272 的 2.7 倍，app GPU 中位为编辑器的 3.0 倍。GPU 占用中位 98%、最高 99%，频率 1785 至 1897 MHz，P0。
- 渲染约 65 fps；每步 6 帧只占 45%（NoMask）与 41%（StarLine），其余多为 5 帧。FrameLog 迟到帧 1902、2091。合成器漏帧都为 0。
- 归 GPU 的丢帧前约 6 帧里 GPU 忙于 app 的比例中位约 0.85，编辑器的丢帧最多 0.35。CPU 侧的多为主线程超周期，但主线程时间含等待，GPU 饱和时与 GPU 分不开。
- 每分钟丢帧 9.6% 至 11.8%，整段均匀，最后 720 步与整段相近。
- StarLine 比 NoMask 多 0.7 个百分点，app GPU 中位多 0.1 ms；各一轮，分不出是否大于轮间差。
- FrameLog 的 gpuMs 中位 14.98、15.09 ms，比 telemetry 的 app GPU 时间多约 1.3 ms，来源未查。
- 每段最后一步保存日志时，同一 app 帧连续显示 36 个合成帧（约 0.5 秒），在窗口外。

编辑器与 exe 之差：exe 一直按 renderScale 1.642 渲染，GPU 饱和；编辑器在 Play 几秒后把眼缓冲重建为 2064×2272，GPU 有余量，丢帧少且来自 CPU 侧。已跑 12 人实验的 NoMask 约 66 fps（docs/observer-logs.md）与本次相近，推断当时同样 GPU 饱和。

限制：各条件一轮；PC 端 telemetry 看不到 Link 编码、传输与头显端的丢失（推断）；归因的门限 0.7 只由这两组数据定。原始数据在仓库外的构建目录。
