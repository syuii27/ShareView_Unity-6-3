# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标、范围外问题。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
以星点加白线为主方案准备下次实验，见 docs/direction.md。

## 计划：固定渲染帧率
不做：程序限帧到 60，不能整除 72，会抖。
1. 用户在本机复测：Link 不改并记下刷新率，戴头显用 Build Program/ShareView_4_0715 的 Record1_Without、Record1_With 各播一次；NoMask 63 至 67、PointOnly 36 至 44 fps 即与实验一致，PointOnly 近 70 先查设置差异。
2. SessionMeta 加逐帧时间分布、掉帧数与样本时间戳；编辑器里平均值应与 actualRenderFps 相符。
3. 用 Profiler 查 PointOnly 比 NoMask 慢近一半的原因。
4. 由用户实测二选一：各条件稳在 72，或调试工具强制半帧（推断 72 Hz 下为 36，关 ASW）；验收为各条件逐帧时间相同、无掉帧。

## 计划：星点加白线
不做：不改共享画面；条件定前不动下拉框；排列与线的形态不进菜单。
1. 用户在头显看 B1、B2（k 0 即只有星点）与 C1 至 C4，定 C 平行还是按各星流动、排列与去留；再找正式样本外的人定深度、星距、星径、k 与线的参数，查双像与挡箱子。重复帧使条纹一走一停，线的参数有逐帧回放后复核。验收：定值已记下。
2. 新录制：现每 1/15 秒记一次，录制与回放路径固定，会覆盖不可再得的现有文件。先给出每渲染帧记录、读写新目录的改法与影响，由用户定后录 8 至 12 分钟。验收：不重复帧间隔接近渲染帧间隔，旧文件不变。
3. 按所定帧率定回放步率；只有星点、星点加白线以新 masktype 进下拉框，SessionMeta 记规则、参数与代码版本。验收：Local Replay 播完写日志，各条件帧率相同。
4. 由用户定实验方案；正式实验前修键盘 A 的朝向偏差（候选：松开 A 时再对齐），本机 exe 接头显核对各条件与时长。

## 未验证
手柄实际按键；五页菜单与摇杆只在编辑器里用 eval 走过。星场在头显中转头的流畅，联网模式下的表现。
C1 至 C4 只在编辑器里验过；编辑器里 C3 主线程比 B1 多约 1 ms，提示本身约 0.3 ms，其余未查。

## 搁置的目标
A1、B 的调参；docs/cue-optimization.md 随 A1 去留处理。
代码结构调整不单独做：点选定时新点写成独立文件并删环带；改日志时把日志移到 ObserverLog.cs；第一次动实验路径前做行为基线。
RecordDataVisualizer 可能改为看 ObserverLogs，如 PaRot。docs/ 的分工以后再设计。

## 范围外发现的问题
render graph 每次渲染 Sub Camera 都警告缺深度缓冲（Render_tex 无深度），画面无碍，Player.log 约 36 分钟 40 MB。
帧率选 25、35FPS 时每步仍前进 1 帧，相当于 1.67、2.33 倍速（读代码推断）。
FovOnly 与 FullMask 的周边画面随转头转得比真实快约 1.1 至 1.5 倍（按场景数值算）。
1.5 秒清空时钟不随重新播放清零，同一运行里再次回放时相位不同。
VRNetworkInteractable、VRWeapon、VRPlayerRig 的旧版 Input 分支执行到会抛异常，核心场景里执行不到（未运行）。
投射阴影的附加光源放不进 1024×1024 图集，URP 自动降分辨率。
XRI 包为 3.3.1，Starter Assets 样例为 2.3.2。
保存场景会写入 Interaction Info 面板高度，与功能无关。
回放中键盘 WASD 与方向键仍能动 XR Origin（读代码推断）。
同时按住两个 grip 时 TwoHandedGrabMoveProvider 每帧抛异常，XR Origin 不动，Error Pause 开着会暂停 Play。
回放中按 Stop 后下拉框与手柄不恢复。
README 写 All rights reserved，根目录 LICENSE 是 Mirror 的 MIT 许可，由用户定。
修时钟前的日志缺 actualRenderFps，部分缺 actualAverageFps。
Meta Horizon 的 OculusMirror.exe 长开时各占约 30 GB 提交内存，曾使编辑器内存不足崩溃。
