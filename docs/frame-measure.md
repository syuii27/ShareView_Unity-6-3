# 帧率测量

测帧率用的工具、FrameLog 的格式与注意事项。开销来源、验收与判读见 docs/frame-rate.md。

## FrameLog
Local Replay 每段另写 ObserverLogs/FrameLog_<SessionMeta 的后缀>.csv，其余日志不变，启动参数 -noFrameLog 关闭它。每个渲染帧一行：
- time：帧开始时刻（Time.unscaledTimeAsDouble）；qpcSec：该帧 LateUpdate 时的 QueryPerformanceCounter 秒；frame：帧号。
- shown：所示录制帧，与 PaFrameIndex 同义，第一步前为 -1。保存发生在取最后一步的那一帧，最后一步没有行。
- qx、qy、qz、qw：参与者朝向，与 PaRot 同基准，每步第一帧与 PaRot 相同；px、py、pz：追踪空间的头部位置。
- cpuMainMs、cpuRenderMs、gpuMs：FrameTimingManager 的该帧时间，第一行与对不上的帧为空。
开头 # 行为刷新率、开始与保存时的眼缓冲、行数与是否截断、迟到帧（帧间隔超过 1.5 个刷新周期）与最大间隔、每步帧数分布、GPU 时间中位与 99% 分位，完整一段约 3 MB。

## 运行时计数
- Oculus Debug Tool（Meta Horizon\Support\oculus-diagnostics）的 HUD 与 Performance Profiler 显示 app 与合成器掉帧、app CPU 与 GPU 时间、ASW。
- 命令行 OculusDebugToolCLI 发 telemetry begin-capturing <文件> 与 telemetry end-capturing，记下每个合成帧的 JSON 事件（AppFrameIndex、AppGpuRenderDuration、VSyncTime 等，时间为 QPC 秒）与汇总（AppFramesLost、CompositorFramesLost、app CPU 与 GPU 时长），可由脚本启停，约 70 秒 8 MB。app 帧号在相邻合成帧重复即 app 丢了一帧；它的丢帧比 FrameLog 的迟到帧多，FrameLog 只是下限。

## app 内
- XRDisplaySubsystem 与 Oculus 插件 Stats 的掉帧数和 GPU 时间恒为 0，TryGetFramePresentCount 不支持，app 内拿不到运行时掉帧。
- Frame Timing Stats 已开，FrameTimingManager 给主线程、渲染线程与 GPU 时间，结果晚几帧到，发布版里是否有值未验证。它与运行时都用 QueryPerformanceCounter，Mono 的 Stopwatch 在本机与之差约 685 秒。
- 帧间隔只反映 CPU 侧，运行时让 CPU 最多提前一帧排队，GPU 单独迟到时可能看不出（推断）。
- nvidia-smi 可每 100 ms 记 GPU 占用与频率。

## 流程
- 编辑器：进 Play 与 Local Replay 后，用 eval 起一个协程，等 72 帧再 PlaytheRecord，并把私有字段 index 设为帧数减 720（最后 60 秒），以免 eval 的卡顿落在回放里；回放中不发命令，约 64 秒后再查 IsReplayPlaying。
- telemetry：后台运行 OculusDebugToolCLI，标准输入先送 telemetry begin-capturing <文件>，回放结束后再送 telemetry end-capturing 与 exit。
- 统计：两段带 FrameLog 的回放中，qpcSec 与 SessionMeta 起止 UTC 之差在 0.1 秒内一致；取其平均，把每段起止换成 QPC 秒，只数窗口内 app 帧号重复的合成帧。FrameLog 的 gpuMs 中位与 telemetry 的 app GPU 时间相近（4.46 对 4.56 ms）。
- exe：没有 eval，用户在头显里按 A、B 开始，B 从第 0 帧播完整段；telemetry 在之前启动、之后停止，窗口同样按 SessionMeta 换算。

## 注意
- 头显放桌上会熄屏，开 Debug Tool 的跳过接近传感器并贴住接近传感器也一样；熄屏时编辑器不锁 72 Hz，测量时要戴着或一直拿着。
- 每次 unity command eval 都让编辑器卡一下，回放中轮询会造成丢帧；测量时只在回放前后发命令。
