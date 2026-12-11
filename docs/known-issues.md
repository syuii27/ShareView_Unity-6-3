# 已知问题

工作中发现、不属于当时目标、尚未处理的问题。处理或确认无关后删去对应行。

FovOnly、PointOnly、FullMask 下 render graph 每帧警告 Sub Camera 的 Render_tex 缺深度缓冲，画面无碍，Player.log 约 36 分钟 40 MB；PointOnly 不显示它的输出，仍每帧渲染。
帧率选 25、35FPS 时每步仍前进 1 帧，相当于 1.67、2.33 倍速（读代码推断）。
FovOnly 与 FullMask 的周边画面随转头转得比真实快约 1.1 至 1.5 倍（按场景数值算）。
1.5 秒清空时钟不随重新播放清零，同一运行里再次回放时相位不同。
VRNetworkInteractable、VRWeapon、VRPlayerRig 的旧版 Input 分支执行到会抛异常，核心场景里执行不到（未运行）。
投射阴影的附加光源放不进 1024×1024 图集，URP 自动降分辨率。
XRI 包为 3.3.1，Starter Assets 样例为 2.3.2。
保存场景会写入 Interaction Info 面板高度，无关功能。
Stop 后再进 Local Replay 不重新对齐，要再按 A；InitLocalReplay 只运行一次，默认下拉值也不重设（后者读代码推断）。
同时按住两个 grip 时 TwoHandedGrabMoveProvider 每帧抛异常，XR Origin 不动，Error Pause 开着会暂停 Play。
回放中按 Stop 后下拉框与手柄不恢复。
README 写 All rights reserved，根目录 LICENSE 是 Mirror 的 MIT 许可，由用户定。
修时钟前的日志缺 actualRenderFps，部分缺 actualAverageFps。
OculusMirror.exe 长开时各占约 30 GB 提交内存，曾使编辑器内存不足崩溃。
MotionCueDebug.cs 里段落默认值的注释仍写 13FPS，回放默认已是 12FPS。
录制 2 的包里日志的 recordIndex、recordLabel 与文件名仍为 0、Record 1、Rec1，要按 sampleCount（3776、3443）或包分辨。
SessionMeta 的 endTimeUtc 与 durationSeconds 在写完 PaPos、PaRot、PaFrameIndex 后才取，含最后一步后的两帧与保存时间，完整一段约多 0.33 秒加两帧。
Tools/frame-report.py 的 cpu-main 归因在主线程超过一个周期时成立，但主线程时间含等帧节拍，约一半的帧都超过，renderScale 1.2 至 1.3 时丢帧几乎都被归为 cpu-main，不能据此定因。
renderScale 大于 1 的丢帧未处理。每段按 B 以外丢帧 NoMask/StarLine：1 为 0/0，1.2 为 15/13，1.25 为 18/12，1.3 为 12/19，关部分后台程序重测 1.3 的 NoMask 为 26，1 加像素密度 1.2（每眼 2480×2720）为 19/20；每步仍 6 帧，少数隔帧连掉。孤立丢帧大多来自 NVIDIA Display Container LS 服务的一个线程：它随十几个后台程序约每 1.01 秒被同一次定时器唤醒，做一串查询适配器与驱动私有调用，历时 3 至 5 ms；若在合成器取帧后 0.5 至 0.95 ms 开始，下一帧 GPU 工作晚约 4 ms 开始，提交到完成 9.7 至 14.1 ms（平时约 7 ms），赶不上取帧；renderScale 1 每帧约 4.4 ms 来得及（推断）。同一周期使合成器 Present 偶尔晚 0.4 至 2.5 ms，renderScale 1、USB、Air Link 下都有，实验电脑周期 1.007 至 1.009 秒。停掉该服务后 1.2 的 NoMask 丢帧降到 3，合成器晚到由 24 至 55 降到 7，仍未达验收；其余一次伴随 Claude 桌面应用查询显卡，余下未查。依据为与 telemetry 对齐的 wpr 跟踪（空闲、1.2 回放）与停服务后一段，各一次，其间电脑似乎重启过；原始数据在仓库外 ShareViewBuilds 的 rs-1.2，跟踪未保留。
docs/frame-rate.md 写 Link 应用提示本机驱动会卡顿、建议回退到 591.86 或更早，与 Meta 帮助页不符：595.71 至 621.13 有画面冻结问题，本机 621.14 为修复版；未在 Link 应用里再核对。
