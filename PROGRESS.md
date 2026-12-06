# PROGRESS.md

只记未完成的事：目标与批准的计划、下一步、待定与未验证事项、搁置的目标。范围外发现的问题写进 docs/known-issues.md。更新时覆盖为当前快照，完成的删除，不记流水账。

## 当前目标
以星点加线为主方案（下拉框的 StarLine），用录制 1、2 做单日实验，见 docs/experiment.md。已定：回放每秒 12 步，72 Hz 下两条件在本机与实验电脑都达到 docs/frame-rate.md 的验收；StarLine 用 StarLineCue.cs 第 1 版，规则与参数见 docs/motion-cue-designs.md，改动时加版本号。

## 计划
不做：新录制或改录制文件；多日实验；工具里加连线星场；纹理类提示；改共享画面；限帧到 60（不整除 72 会抖）；改观察者日志；Android 构建；给 Render_tex 加深度。
1. 找正式样本外的人在头显里看一次：确认 StarLine 的线参数，并对比回放插不插值。看什么见 docs/motion-cue-tool.md，依据见 docs/line-look.md、docs/line-cue.md 与 docs/frame-rate-evidence.md。验收：定下两者，改动写进常数与文档。
2. 正式实验前按 docs/experiment-pc.md 重做录制 1、2 的包（仓库外现有的包里 README 是旧版），在实验电脑上各跑一次两条件。验收：各段达到帧率验收。
待用户定：目标会议；单日两条件、每段约 5 分钟在次序效应下是否够（docs/experiment.md）；正式实验每段用 frame-capture.ps1 记掉帧数后的剔除规则；renderScale 1 可能带来的观感差异，未展开；ObserverLogs 里时间戳 155731 至 162058 及后缀 20261206_141750 至 144148 的 agent 测试产物是否删除。

## 未验证
对比工具的手柄按键、六页菜单与摇杆只在编辑器里用 eval 走过。StarLine 在 exe 里只由用户一人看过录制 2 一段；从星心伸出的长虚线、工具的 trailsByDifference 头显未看；联网模式下未看。

## 搁置的目标
差值线与随转星场的调参。
代码结构调整不单独做：改日志时把日志移到 ObserverLog.cs。
RecordDataVisualizer 可能改为看 ObserverLogs，如 PaRot。
