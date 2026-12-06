# exe 关掉 Sub Camera 后的帧时

条件同 docs/frame-exe-rs1.md 的锁帧一轮：发布版 exe，renderScale 1，每秒 12 步锁帧，编辑器与 OculusMirror 关，镜像窗口开，显示器接核显，USB Link 72 Hz，Debug Tool 中 ASW 关，戴头显。代码多两处：NoMask 与 StarLine 下 Sub Camera 的 Camera 组件关闭；每段结束先黑屏，两帧后保存日志。录制 1 完整段，NoMask、StarLine 在同一次 exe 运行里各一次，FrameLog 开；Tools/frame-capture.ps1 与 Tools/frame-report.py。

| 代码 | 条件 | 丢帧 | 按 B 与结束以外 | app GPU 中位 / 99% 分位 | 每步 6 帧 |
|---|---|---|---|---|---|
| 改前锁帧 | NoMask | 5 | 4 | 6.50 / 7.52 ms | 3774 |
| 改前锁帧 | StarLine | 4 | 3 | 6.47 / 7.59 ms | 3774 |
| 本次 | NoMask | 3 | 1 | 4.35 / 5.36 ms | 3775 |
| 本次 | StarLine | 2 | 1 | 4.36 / 5.39 ms | 3774 |

- 每眼 2064×2272，渲染 71.95 fps，合成器漏帧 0；nvidia-smi 占用中位 45%、46%，改前约 49%。app GPU 中位少约 2.1 ms。
- 每段第一个丢帧在按 B 后 0.01 秒内；StarLine 唯一的 5 帧步是第一步，NoMask 没有。
- 按 B 与结束以外的丢帧在 248.0 与 286.9 秒，前几帧主线程 15 至 17 ms，同改前的模式。改前这类丢帧每段 0 至 4 个，次数太少，分不出关掉 Sub Camera 是否减少了它。
- 结束：同一 app 帧连续显示 33、28 个合成帧（0.46、0.39 秒），是 FrameLog 最后一行之后第二帧；黑屏从最后一步那帧起（读代码），所以停住的是黑屏。改前停住的是最后一行那帧的画面。NoMask 这次停顿的第一个重复合成帧落进 frame-report.py 窗口的末端，计为 1 个丢帧，表中丢帧含它。
- Player.log 全程 204 条缺深度警告，都在第一段保存之前，两段保存之间没有；回放中若渲染 Sub Camera，一段约有 22650 条，推断回放中为 0（日志无时间戳）。
- PaRot 偏航范围约 18°、19°，3776 步里不同值 2657、3216 个，随头变化。
- telemetry 里没有 ASW 的字段，事后查不出 ASW 是否介入。

限制：各条件一轮；USB Link，非 Air Link；原始数据在仓库外的构建目录。
