# 帧率测量

测帧率用的工具、FrameLog 的格式与注意事项。开销来源、验收与判读见 docs/frame-rate.md。

## FrameLog
Local Replay 每段另写 ObserverLogs/FrameLog_<SessionMeta 的后缀>.csv，启动参数 -noFrameLog 关闭它。每个渲染帧一行：
- time：帧开始时刻（Time.unscaledTimeAsDouble）；qpcSec：该帧 LateUpdate 时的 QueryPerformanceCounter 秒；frame：帧号。
- shown：所示录制帧，与 PaFrameIndex 同义，第一步前为 -1。保存在最后一步后第二帧，最后一步没有行。
- qx、qy、qz、qw：参与者朝向，每步第一帧与 PaRot 相同；px、py、pz：追踪空间的头部位置。
- cpuMainMs、cpuRenderMs、gpuMs：FrameTimingManager（Frame Timing Stats 已开，发布版也有值）的该帧时间，第一行与对不上的帧为空。主线程时间从帧开始算，含等待（exe 里中位即帧周期）。gpuMs 中位比 telemetry 编辑器里低约 0.1 ms，exe 里高约 0.5 ms。
开头 # 行为刷新率、开始与保存时的眼缓冲、行数与截断、迟到帧（帧间隔超过 1.5 个周期）与最大间隔、每步帧数分布、GPU 时间中位与 99% 分位。

## 运行时计数
- Debug Tool（Meta Horizon\Support\oculus-diagnostics）的性能 HUD，CLI 用 perfhud set-mode N 切换（0 关）：1 摘要，6 ASW，7 Link 信息，8 Link 详情（Dropped），9 网络（Total Glitches）。只显示不记录，计数起点未查清；测完黑屏时开 OculusMirror 截图读数。
- OculusDebugToolCLI 的 telemetry 记每个合成帧的 app 帧号、提交时刻、app GPU 时间与 VSync（QPC 秒）与汇总，不记 ASW，约 70 秒 8 MB。app 帧号在相邻合成帧重复即丢一帧，比 FrameLog 的迟到帧多，后者只是下限。帧间隔只反映 CPU 侧：CPU 提前排队，GPU 单独迟到可能看不出。只到 PC 合成器，Air Link 的编码、无线与头显端只有 HUD 7 至 9 能看。
- XR 子系统与 Oculus 插件的掉帧数和 GPU 时间恒为 0，app 内拿不到运行时掉帧。

## 脚本
Tools/frame-capture.ps1 在指定进程运行期间录 telemetry 与 nvidia-smi（每 100 ms），另记首尾的 ASW 模式。Tools/frame-report.py 按 SessionMeta 逐段统计，--last-steps N 另算最后 N 步：
- 窗口：有 FrameLog 时从首行到末行那帧首次显示，下一帧是已黑屏的最后一步，其后的重复算结束；丢帧含按 B 那帧的重复。没有时从 SessionMeta 开始到最后一步。
- 归因：合成器漏帧为 compositor；迟到的帧 GPU 超周期，或丢帧前约 6 帧 GPU 忙的比例超过 0.7，为 gpu；否则比提交比平常晚与 GPU 比平常长，取大者；CPU 侧按本帧或前一帧主线程、渲染线程超周期分 cpu-main、cpu-render，都没超为 cpu-other，无 FrameLog 为 cpu；都不晚为 unexplained。

## 流程
- 编辑器：进 Play 与 Local Replay 后用 eval 起协程，等 72 帧再 PlaytheRecord，并把私有字段 index 设为帧数减 720（最后 60 秒），以免 eval 的卡顿落在回放里。
- exe：编辑器开着时 eval 跑 Tools/build-exe.cs，发布版出到仓库外 ShareViewBuilds/latest，用后改名；关编辑器后用 git 还原 ProjectSettings.asset。关 OculusMirror 与后台程序，用 CLI 的 server: asw.Off 关 ASW（会变回 auto），后台起 frame-capture.ps1（一次 exe 运行一份），播完整段。

## 注意
- 头显放桌上会熄屏，开 Debug Tool 的跳过接近传感器并贴住传感器也一样；熄屏时编辑器不锁 72 Hz，测时要戴着或拿着。
- 每次 eval 都让编辑器卡一下，回放中轮询会丢帧，只在回放前后发命令。
