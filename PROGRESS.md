# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标。范围外发现的问题写进 docs/known-issues.md。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
以星点加线为主方案（点作稳定参照，线作反向光流；下拉框的 StarLine，参数暂定），用录制 1、2 做单日实验，见 docs/experiment.md。

## 计划
不做：新录制或改录制文件；多日实验；工具里加连线星场；纹理类提示；改共享画面；限帧到 60（不整除 72 会抖）。
1. 回放与帧率。目标：72 Hz 下两条件达到 docs/frame-rate.md 的验收。不做：插值（f 之后找正式样本外的人在头显里对比再定）；改现有日志；Android 构建。
b. 工具：FrameLog、Frame Timing Stats、telemetry 与 nvidia-smi 已在编辑器里验过，见 docs/frame-measure.md 与 docs/frame-editor-baseline.md。剩：启停 telemetry 写成 Tools 里的脚本；exe 里核对 FrameTimingManager 与眼缓冲，再比 FrameLog 开关，差别超过轮间差就去掉朝向与位置。
d. exe 基线（下一步）：编辑器 GPU 有余量、丢帧来自主线程尖峰，编辑器筛查不做。用当前代码构建 exe，关编辑器与 OculusMirror，戴头显，NoMask 与 StarLine 交替各 3 轮，加一对 FrameLog 开关，每轮录 telemetry 与 nvidia-smi，流程见 docs/frame-measure.md；B 只能从头播约 315 秒，要短段先定是否加启动参数。另比镜像窗口开关与显示器改接 RTX 3060。验收：每个丢帧归到 GPU、CPU 或合成与 Link，解释编辑器与 exe 之差。
e. 逐项减负，每项批准后做、按 d 重测、无效即退回：NoMask 与 StarLine 下关 Sub Camera 的 Camera 组件；去掉无人用的深度、不透明纹理与后处理；镜像窗口或显示器接法；后台程序、固定 Link 分辨率。仍不够再试降 Link 渲染分辨率（线要复看）与阴影。
f. 实验电脑 Air Link 验收：两段录制、两条件各 2 次全达标；步率暂定每秒 12 步（头显里与 13 步差别不大）。
2. 定提示：深度 0.8 m、星距 15°、星径 1° 为默认。用户按暂定回放在 72 Hz 下看对比工具，线基本定为长虚线：长 10°、周期 7.5°、每端渐隐 2.5°，比过的见 docs/line-look.md；不透明度暂定 0.7；StarLine 用线在格心的一种，参数为 StarLineCue.cs 的常数，改动时加版本号，从星心伸出（缩为 8°）的仍可在工具里比；再定中心圆外 5° 内线变淡是否保留；看什么见 docs/motion-cue-tool.md，依据见 docs/line-look.md，画面亮度与可见度见 docs/line-contrast.md，跟随转头可开 trailsByDifference 对比。再由正式样本外的人定线参数。验收：定值写进常数与文档。
3. 实验前本机 exe 接头显核对两条件与时长，顺带确认键盘 A 与 WASD 不再转动或移动视角。
未决：目标会议；单日两条件、每段约 5 分钟在次序效应下是否够，见 docs/experiment.md。ObserverLogs 里时间戳 155731 至 162058 的文件是 agent 测试产物，用户确认后可删。

## 未验证
手柄实际按键；六页菜单与摇杆只在编辑器里用 eval 走过。Local Replay 中关掉键盘移动只在编辑器里用模拟按键验过。星场在头显中转头的流畅，联网模式下的表现。
StarLine 在编辑器里用 eval 验过：两段录制与工具里线在格心的一种逐帧一致，NoMask 及它的位置与帧号日志同改前基线，每步帧数分布相同；头显里只看过外观，exe 未看。星点加线的线只在编辑器里验过：从星心伸出与在格心的长虚线及中心圆下移 5.5° 只用 eval 走过，线的顶点离圆心至少 24.75°，画线每帧约 0.09 ms；外观的比较只是离线复刻；按步判断停住、按转速差显隐与 0.1 秒显隐头显未看，起伏是否看得出未知。

## 搁置的目标
差值线与随转星场的调参。
代码结构调整不单独做：改日志时把日志移到 ObserverLog.cs。
RecordDataVisualizer 可能改为看 ObserverLogs，如 PaRot。
