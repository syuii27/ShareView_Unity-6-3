# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标、范围外问题。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
先固定下次实验的渲染帧率，再定步率，依据见 docs/observer-logs.md；A1、A2、B1 照旧优化，见 docs/cue-optimization.md。

## 计划：固定渲染帧率
不做：程序限帧到 60，不能整除 72，会抖。
1. 由用户在本机复测：Link 不改并记下刷新率，戴头显用 Build Program/ShareView_4_0715 的 Record1_Without、Record1_With 各播完一次；NoMask 63 至 67、PointOnly 36 至 44 fps 即与实验一致，PointOnly 近 70 先查设置差异。
2. SessionMeta 加逐帧时间分布、掉帧数与样本时间戳；编辑器里平均值应与 actualRenderFps 相符。
3. 用 Profiler 查 PointOnly 比 NoMask 慢近一半的原因。
4. 由用户实测二选一：各条件稳在 72，或调试工具强制半帧（推断 72 Hz 下为 36，关 ASW）；验收为各条件逐帧时间相同、无掉帧。
5. 按所定帧率定回放步率。

## 下一步
1. 头显调参轮，由用户做：先定 cue-optimization.md 的 B3、B5 与外观；看平滑后的 A2，仍抽动就删去；简单看 B2 留不留；再定记录方式，按 docs/motion-cue-tool.md 的五页调 k、深度、大小与星距。
2. 由用户在头显做操纵检查，再用完整回放各自与 NoMask 比舒适度与箱子任务。
3. 选中的变体接入下拉框，方式待定：现只有 PointA、PointB 两格。SessionMeta 记下所用规则与代码版本，再定对比工具留不留。
4. 本机 exe 接头显核对新点显示与两段时长；StreamingAssets 现为录制 1，录制 2 要用含它的构建。
5. 下次实验前修键盘 A 的朝向偏差，候选为松开 A 时再对齐，由用户定。

## 未验证
手柄实际按 A、B、食指扳机与辅助扳机；五页菜单、摇杆只认前后、辅助扳机只进不退只在编辑器里用 eval 走过。A1、A2、B1、B2 在头显中转动的流畅与延迟、改为视角后的大小与线长、各深度的双像与遮挡、参与者转头时的表现；叠在操作者画面上是否不明显；新点在联网模式下的表现。
不接头显的 exe 中 PaRot 整段为常量，推断 TrackedPoseDriver 这时不驱动相机，来源未查。

## 搁置的目标
代码结构调整不单独做：点选定时新点写成独立文件并删环带；改日志时把日志移到 ObserverLog.cs；第一次动实验路径前做行为基线。
RecordDataVisualizer 后续可能改为看每次运行的 ObserverLogs，如 PaRot。
docs/ 的分工与规则以后再设计：多份边做边写，可能大多冗余；先完成 A、B 优化。

## 范围外发现的问题
render graph 每次渲染 Sub Camera 都警告缺深度缓冲（Render_tex 无深度），画面无碍，Player.log 约 36 分钟 40 MB。
帧率选 25、35FPS 时每步仍前进 1 帧，相当于 1.67、2.33 倍速（读代码推断）。
FovOnly 与 FullMask 的周边画面随转头转得比真实快约 1.1 至 1.5 倍（按场景数值算，未验证）。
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
