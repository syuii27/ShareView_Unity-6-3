# 帧率测量

测帧率用的工具、FrameLog 的格式与注意事项。开销来源、验收与判读见 docs/frame-rate.md。

## FrameLog
Local Replay 每段另写 ObserverLogs/FrameLog_<SessionMeta 的后缀>.csv，其余日志不变，启动参数 -noFrameLog 关闭它。每个渲染帧一行：
- time：帧开始时刻（Time.unscaledTimeAsDouble）；qpcSec：该帧 LateUpdate 时的 QueryPerformanceCounter 秒；frame：帧号。
- shown：所示录制帧，与 PaFrameIndex 同义，第一步前为 -1。保存在取最后一步的那一帧，最后一步没有行。
- qx、qy、qz、qw：参与者朝向，每步第一帧与 PaRot 相同；px、py、pz：追踪空间的头部位置。
- cpuMainMs、cpuRenderMs、gpuMs：FrameTimingManager（Frame Timing Stats 已开，发布版也有值）的该帧时间，第一行与对不上的帧为空。主线程时间从帧开始算，含等待（exe 里中位即帧周期）。gpuMs 中位比 telemetry 编辑器里低约 0.1 ms，exe 里高约 0.5 ms。
开头 # 行为刷新率、开始与保存时的眼缓冲、行数与是否截断、迟到帧（帧间隔超过 1.5 个刷新周期）与最大间隔、每步帧数分布、GPU 时间中位与 99% 分位，完整一段约 3 MB。

## 运行时计数
- Debug Tool（Meta Horizon\Support\oculus-diagnostics）的 HUD 与 Performance Profiler 显示 app 与合成器掉帧、CPU 与 GPU 时间、ASW。
- OculusDebugToolCLI 的 telemetry 记每个合成帧的 app 帧号、提交时刻、app GPU 时间与 VSync（QPC 秒）与汇总，约 70 秒 8 MB。app 帧号在相邻合成帧重复即丢一帧，比 FrameLog 的迟到帧多，后者只是下限。帧间隔只反映 CPU 侧：CPU 提前排队（编辑器里在合成前约 8 ms 提交，GPU 饱和的 exe 约 25 ms），GPU 单独迟到可能看不出。
- XR 子系统与 Oculus 插件的掉帧数和 GPU 时间恒为 0，app 内拿不到运行时掉帧；Mono 的 Stopwatch 与 QPC 在本机差约 685 秒。

## 脚本
Tools/frame-capture.ps1 在指定进程运行期间录 telemetry 与 nvidia-smi（每 100 ms）。Tools/frame-report.py（Python 3 标准库）按 SessionMeta 逐段统计，--last-steps N 另算最后 N 步：
- 窗口：从 SessionMeta 开始（按 FrameLog 首行 qpcSec 换到 QPC）到最后一步（加步数减 1 个步长），各段算出的时差相差 15 ms 内。endTimeUtc 在写完日志后才取，不用。
- 归因：合成器漏帧为 compositor；迟到的帧 GPU 超周期，或丢帧前约 6 帧 GPU 忙的比例超过 0.7，为 gpu；否则比提交比平常晚与 GPU 比平常长，取大者；CPU 侧按本帧或前一帧主线程、渲染线程超周期分 cpu-main、cpu-render，都没超为 cpu-other，无 FrameLog 为 cpu；都不晚为 unexplained。
重算编辑器基线的数字同其报告，只第一轮因不含保存少 1 个丢帧。

## 流程
- 编辑器：进 Play 与 Local Replay 后用 eval 起协程，等 72 帧再 PlaytheRecord，并把私有字段 index 设为帧数减 720（最后 60 秒），以免 eval 的卡顿落在回放里；回放中不发命令。
- exe：编辑器开着时 eval 跑 Tools/build-exe.cs，发布版出到仓库外的 ShareViewBuilds/latest，用后改名；关编辑器后用 git 还原 ProjectSettings.asset。关 OculusMirror，后台起 frame-capture.ps1（一次 exe 运行一份），用户戴着或拿着头显按 A、B 播完整段约 315 秒。

## 注意
- 头显放桌上会熄屏，开 Debug Tool 的跳过接近传感器并贴住传感器也一样；熄屏时编辑器不锁 72 Hz，测时要戴着或拿着。
- 每次 eval 都让编辑器卡一下，回放中轮询会丢帧，只在回放前后发命令。
