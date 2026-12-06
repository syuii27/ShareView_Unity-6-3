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
