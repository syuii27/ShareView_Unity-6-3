# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标。范围外发现的问题写进 docs/known-issues.md。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
以星点加线为主方案（点作稳定参照，线作反向光流；下拉框的 StarLine，参数暂定），用录制 1、2 做单日实验，见 docs/experiment.md。

## 计划
不做：新录制或改录制文件；多日实验；工具里加连线星场；纹理类提示；改共享画面；限帧到 60（不整除 72 会抖）。
1. 回放与帧率。目标：72 Hz 下两条件达到 docs/frame-rate.md 的验收。不做：插值（d 之后找正式样本外的人在头显里对比再定）；改现有日志；Android 构建。现状见 docs/frame-rate.md 的 exe 实测。每项改动后按 docs/frame-measure.md 的 exe 流程测两条件。按序：
a. Sub Camera 与警告（下一步）：Sub Camera 在 NoMask 与 StarLine 下不显示，仍每帧渲染并警告缺深度缓冲（docs/known-issues.md）。先定关它的 Camera 组件还是给 Render_tex 加深度，可一并去掉无人用的深度、不透明纹理与后处理（docs/frame-rate.md）。验收：警告消失，丢帧与 GPU 不变差。
b. 本机 Air Link：本机改用 Air Link 测两条件。PC 端 telemetry 看不到无线与头显端的丢失，要另找办法或注明。
c. 待定：零星单帧丢帧（多在主线程 16 至 18 ms 之后）是连 Profiler 查来源还是放宽验收；每段结束保存日志时画面停约 0.5 秒，可改为先黑屏再保存。镜像与显示器接法、后台程序、Link 分辨率、阴影留作不达标时的备选。
d. 实验电脑 Air Link 验收：时间要短，原定两段录制、两条件各 2 次（约 45 分钟）太长，先提出更短的方案经用户定。exe 与 Tools/frame-capture.ps1 拷过去，capture 与 ObserverLogs 拷回本机分析。步率每秒 12 步（头显里与 13 步差别不大，只有 12 步锁帧）。
2. 定提示：深度 0.8 m、星距 15°、星径 1° 为默认。用户按暂定回放在 72 Hz 下看对比工具，线基本定为长虚线：长 10°、周期 7.5°、每端渐隐 2.5°，比过的见 docs/line-look.md；不透明度暂定 0.7；StarLine 用线在格心的一种，参数为 StarLineCue.cs 的常数，改动时加版本号，从星心伸出（缩为 8°）的仍可在工具里比；再定中心圆外 5° 内线变淡是否保留；看什么见 docs/motion-cue-tool.md，依据见 docs/line-look.md，画面亮度与可见度见 docs/line-contrast.md，跟随转头可开 trailsByDifference 对比。再由正式样本外的人定线参数。验收：定值写进常数与文档。
3. 实验前本机 exe 接头显核对两条件与时长，看一次 renderScale 1 的画面与线的外观，顺带确认键盘 A 与 WASD 不再转动或移动视角。
未决：目标会议；单日两条件、每段约 5 分钟在次序效应下是否够，见 docs/experiment.md。ObserverLogs 里时间戳 155731 至 162058 的文件是 agent 测试产物，用户确认后可删。

## 未验证
步进锁帧只在本机 USB Link 下测过，Air Link 下未测。手柄实际按键；六页菜单与摇杆只在编辑器里用 eval 走过。Local Replay 中关掉键盘移动只在编辑器里用模拟按键验过。星场在头显中转头的流畅，联网模式下的表现。
StarLine 在编辑器里用 eval 验过：两段录制与工具里线在格心的一种逐帧一致，NoMask 及它的位置与帧号日志同改前基线，每步帧数分布相同；头显里只看过外观，exe 未看。星点加线的线只在编辑器里验过：从星心伸出与在格心的长虚线及中心圆下移 5.5° 只用 eval 走过，线的顶点离圆心至少 24.75°，画线每帧约 0.09 ms；外观的比较只是离线复刻；按步判断停住、按转速差显隐与 0.1 秒显隐头显未看，起伏是否看得出未知。

## 搁置的目标
差值线与随转星场的调参。
代码结构调整不单独做：改日志时把日志移到 ObserverLog.cs。
RecordDataVisualizer 可能改为看 ObserverLogs，如 PaRot。
