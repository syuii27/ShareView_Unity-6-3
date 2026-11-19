# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标、范围外问题。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
不再加入方法 C，按 A1、A2、B1 各自依据的理论优化并验证，正式下拉框不动；调参轮的条目与数字见 docs/cue-optimization.md。

## 下一步
1. 测实验电脑渲染帧率，由用户做：Link 刷新率同当时，戴头显分遮罩跑完回放，读 SessionMeta 的 actualRenderFps，按修正前时钟（每步 1/15 秒取整到整帧）换算回放帧率。
2. 调参前：用两段录制算 A1 门限的推荐值；改为键盘调参，数字键选参数（如 1 为 k、2 为深度），上下方向键调，先处理方向键冲突（见范围外）；考虑点径与星径合一。
3. 头显调参轮，由用户做：先看平滑后的 A2，仍抽动就删去；再定判断方法与记录方式，按 docs/motion-cue-tool.md 的页逐项调。
4. 由用户拷来实验电脑上的正式 ObserverLogs，统计观察者头动，判断门限与 B1 的跟随问题是否重要。
5. 由用户在头显做操纵检查，再用完整回放各自与 NoMask 比舒适度与箱子任务。
6. 把选中的变体接入下拉框，方式待定：现只有 PointA、PointB 两格。SessionMeta 记下所用规则与代码版本，再定对比工具留不留。
7. 在本机用 exe 接头显验证（配置与实验电脑相同）：核对两段时长与新点的显示；StreamingAssets/RecordData 现为录制 1，录制 2 要用含它的构建。
8. 改观察者日志：内容待定，候选是每个样本记时间戳，因步间隔被渲染帧量化。
9. 下次实验前修键盘 A 的朝向偏差，候选做法是松开 A 时再对齐一次，由用户定。

## 待定
回放帧率按实测定，非 13 时有一段时长出 250 至 300 秒。
屏蔽前的构建回放中摇杆能转 XR Origin，日志待查（正式日志不在本机）：快速转向是 PaRot 竖直轴一步 45° 或 180°，连续转向分不出。
调参轮前：B3、B5 与外观，见 docs/cue-optimization.md。

## 未验证
手柄实际按 A、B 与食指扳机；摇杆各页只在编辑器里用 eval 走过。A1、A2、B1 在头显中转动的流畅与延迟、改为视角后的大小与线长、各深度的双像与遮挡、参与者转头时的表现；叠在操作者画面上是否不明显；录制 2 的时长；新点在联网模式下的表现。
不接头显的 exe 中 PaRot 整段为常量，推断是 TrackedPoseDriver 这时不驱动相机，具体来源未查。

## 搁置的目标
代码结构调整不单独做：点选定时新点写成独立文件并删环带；改日志时把日志移到 ObserverLog.cs；第一次动实验路径前做行为基线。
RecordDataVisualizer 后续可能改为看每次运行的 ObserverLogs，如 PaRot。
docs/ 的分工与规则以后再设计：多份是边做边写的，可能大多冗余；先完成 A、B 优化。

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
修回放时钟前的日志没有 durationSeconds。
