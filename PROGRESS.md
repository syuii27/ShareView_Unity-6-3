# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标、范围外问题。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
选定并修改运动补偿点，候选是 docs/motion-cue-designs.md 的 8 个变体。

## 下一步
1. 头显筛选，由用户做：按 docs/motion-cue-designs.md 看 8 个变体，线宽与圆框粗细要在头显里看。
2. 选定后把规则放进下拉框的 PointA、PointB，替换原位移公式与环带点阵，SessionMeta 记下所用规则，再定对比工具留不留。
3. 在本机用 exe 接头显验证（配置与实验电脑相同）：核对两段时长与 PointA、PointB 的显示；StreamingAssets/RecordData 现为录制 1，录制 2 要用含录制 2 的构建。
4. 记录参与者头部位置：方案待讨论，agent 建议同时给每个样本记时间戳，步间隔被渲染帧量化，72 与 90 Hz 下为 66.7 至 83.3 ms。
5. 下次实验前修键盘 A 的朝向偏差，候选做法是松开 A 时再对齐一次，由用户定。

## 待定
选哪些变体；A 的 k 与门限细调（k 0.6 较合适，门限先不调）。若要比较 A 与其他方案的形式差异，agent 建议让移动量接近，约 40%。
15 个变体的完整实现只在本机的 stash@{0}，不再需要时由用户丢弃。

## 未验证
手柄上实际按辅助扳机、A、B、食指扳机；8 个变体在头显中的观感与参与者转头时的表现；点有无双像；点叠在操作者画面上是否不明显；录制 2 的时长；新点在联网模式下的表现。
不接头显的 exe 中 PaRot 整段为常量，推断是 TrackedPoseDriver 这时不驱动相机，具体来源未查。

## 搁置的目标
核对实验电脑回放的实际渲染帧率，可查 SessionMeta 的 actualRenderFps。
代码结构调整不单独做：点选定时新点写成独立文件，同时删环带；加头部位置记录时把日志移到 ObserverLog.cs；第一次动实验路径之前做行为基线。
RecordDataVisualizer 后续可能改成查看每次运行的 ObserverLogs，例如观察者头部运动：转动在 PaRot 里，位置没有记录。

## 范围外发现的问题
render graph 每次渲染 Sub Camera 都警告缺深度缓冲（Render_tex 深度为 None），画面不受影响，Player.log 约 36 分钟 40 MB。
帧率选 25、35FPS 时每步仍前进 1 帧，相当于 1.67、2.33 倍速（读代码推断）。
FovOnly 与 FullMask 的周边画面随转头转得比真实快约 1.1 至 1.5 倍（按场景数值计算，未验证）。
1.5 秒清空时钟不随重新播放清零，同一次运行里第二次回放的清空相位不同。
VRNetworkInteractable、VRWeapon、VRPlayerRig 的旧版 Input 分支执行到会抛异常，核心场景里执行不到（未运行）。
投射阴影的附加光源放不进 1024×1024 图集，URP 自动降分辨率。
XRI 包为 3.3.1，Starter Assets 样例为 2.3.2。
保存场景会写入 Interaction Info 面板的高度，与功能无关。
README 写 All rights reserved，根目录 LICENSE 是 Mirror 的 MIT 许可，由用户定。
修回放时钟之前的早期构建每步占整数个渲染帧，按模拟 72 fps 时长多 4%，36 至 37 fps 多 22% 至 25%，80 fps 少 6%，更早的日志没有 durationSeconds。
