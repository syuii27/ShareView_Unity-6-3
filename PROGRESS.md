# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标、范围外问题。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
以星点加线为主方案（点作稳定参照，线作反向光流，形态与样式待定），用录制 1、2 做单日实验，见 docs/direction.md。

## 计划
不做：新录制或改录制文件；多日实验；工具里加连线星场；纹理类提示；改共享画面；限帧到 60（不整除 72 会抖）。
帧率暂缓，提示参数先按 72 fps 调，若改半帧再复核条纹上限。
1. 回放暂定每秒 12 步（0.8 倍速，约 315、287 秒），头显里与 13 步差别不大，再定。重复帧几乎都是单帧、约每 3 帧一次；头显里补帧后方块最抖，按更新时刻重排或略好于原样但不确定，暂不处理。
2. 固定帧率（暂缓）：12FPS 为默认；日志不改，逐帧量用临时 eval 测。exe 下 NoMask 50 至 67 fps，波动大，编辑器约 71.4，见 docs/observer-logs.md；临时关掉 NoMask 下的 Sub Camera 后 69.1 fps、无警告，仅一次；ASW 全关，波动原因未查，Link 应用提示显卡驱动有已知问题；再由用户选 72 或强制半帧。验收：NoMask 只差所改之处，两条件逐帧时间相同、无掉帧、每步帧数相同。
3. 定提示：用户按暂定回放在 72 Hz 下看 B1、B2、C1 至 C7，定线的形态与不透明度、排列、深度（0.6 至 0.8 m）；看什么见 docs/motion-cue-tool.md 与 docs/cue-depth.md，另查亮墙可见度，跟随转头可开 trailsByDifference 对比。再由正式样本外的人定星距、星径与线参数。验收：定值已记下。
4. 先存 NoMask 回放日志作基线，再把星点加线以新 masktype 加进下拉框，SessionMeta 记规则、参数与代码版本。验收：NoMask 日志与基线一致，两条件各播完写日志。
5. 实验前修键盘 A 的朝向偏差，候选为松开 A 时再对齐；本机 exe 接头显核对两条件与时长。

## 未验证
手柄实际按键；六页菜单与摇杆只在编辑器里用 eval 走过。星场在头显中转头的流畅，联网模式下的表现。
C1 至 C7 只在编辑器里验过，C3 主线程比 B1 多约 1 ms，C7 画线约 1 ms；截断端渐隐、细线变淡、按步判断停住、按转速差显隐与 0.1 秒显隐头显未看，起伏是否看得出未知。

## 搁置的目标
A1、B 的调参；docs/cue-optimization.md 随 A1 去留处理。
代码结构调整不单独做：点选定时新点写成独立文件并删环带；改日志时把日志移到 ObserverLog.cs。
RecordDataVisualizer 可能改为看 ObserverLogs，如 PaRot。docs/ 的分工以后再设计。

## 范围外发现的问题
render graph 每次渲染 Sub Camera 都警告缺深度缓冲（Render_tex 无深度），画面无碍，Player.log 约 36 分钟 40 MB。
帧率选 25、35FPS 时每步仍前进 1 帧，相当于 1.67、2.33 倍速（读代码推断）。
FovOnly 与 FullMask 的周边画面随转头转得比真实快约 1.1 至 1.5 倍（按场景数值算）。
1.5 秒清空时钟不随重新播放清零，同一运行里再次回放时相位不同。
VRNetworkInteractable、VRWeapon、VRPlayerRig 的旧版 Input 分支执行到会抛异常，核心场景里执行不到（未运行）。
投射阴影的附加光源放不进 1024×1024 图集，URP 自动降分辨率。
XRI 包为 3.3.1，Starter Assets 样例为 2.3.2。
保存场景会写入 Interaction Info 面板高度，无关功能。
回放中键盘 WASD 与方向键仍能动 XR Origin（读代码推断）。
同时按住两个 grip 时 TwoHandedGrabMoveProvider 每帧抛异常，XR Origin 不动，Error Pause 开着会暂停 Play。
回放中按 Stop 后下拉框与手柄不恢复。
README 写 All rights reserved，根目录 LICENSE 是 Mirror 的 MIT 许可，由用户定。
修时钟前的日志缺 actualRenderFps，部分缺 actualAverageFps。
OculusMirror.exe 长开时各占约 30 GB 提交内存，曾使编辑器内存不足崩溃。
