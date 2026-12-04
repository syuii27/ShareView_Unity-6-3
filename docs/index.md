# 文档索引

每份文档一行：类型、负责什么、何时读。类型决定留存与删除：
参考：项目里现有的东西与当前方案。代码或方案变了，在同一次改动里改；功能删了就删对应段落。
依据：文献、推导与测量。被参考文档或 DECISIONS.md 引用才留；所依的规则变了，仍被引用的注明口径，其余删去。
报告：某次测量或实验的结果，写明条件，写完不改。原始数据不在仓库或无法重测的长期保留，能重测的被新报告取代即删。
计划只写在 PROGRESS.md，不另建文档。删去的内容不留标记、不建归档，历史在 git。

- 参考 docs/architecture.md：目录、脚本、运行模式、场景对象与数据路径。改脚本、场景、网络或数据格式前读。
- 参考 docs/unity-cli.md：用 Unity CLI 操作编辑器，用 eval 驱动回放。验证改动或换机时读。
- 参考 docs/motion-cue-designs.md：下拉框的提示与对比工具各变体的规则。改点、星、线、StarLineCue 或 MotionCueDebug 前读。
- 参考 docs/motion-cue-tool.md：对比工具的用法、菜单与它的全部默认值，头显里的观察要点。用工具、查工具的默认值或改 MotionCueDebug 前读。
- 参考 docs/experiment.md：下次实验的条件、录制与指标。讨论或准备实验前读。
- 参考 docs/known-issues.md：发现了但没处理的问题。碰到异常或改相关代码前读，发现新问题时写进去。
- 参考 docs/frame-rate.md：头显里帧时的开销来源、验收与判读。测帧率、改渲染设置或相机前读。
- 参考 docs/frame-measure.md：测帧率的工具、FrameLog 的列与注意事项。测帧率或读 FrameLog 前读。
- 依据 docs/direction.md：研究前提、冲突来源与主方案的依据。讨论方向或主方案前读。
- 依据 docs/cue-evidence.md：提示的理论依据与录制统计。改提示或调参数前读。
- 依据 docs/line-cue.md：线的设计原则、先例与各候选的用意。改线前读。
- 依据 docs/line-look.md：线的外观与动法的离线实测与文献。改线的颜色、条纹、淡入淡出或动法前读。
- 依据 docs/star-layout.md：星的颗数、跳动与排列、星数、空白区的文献。选或改星点前读。
- 依据 docs/cue-depth.md：点与星的深度的影响、证据与推断。讨论或改深度前读。
- 依据 docs/frame-rate-evidence.md：掉帧时的显示、刷新率与步率、实验保证帧时的做法、回放插值的证据。定刷新率、步率或是否插值前读。
- 报告 docs/line-contrast.md：录制 1、2 里线背后的画面亮度与白线在各不透明度下的可见度。定线的不透明度前读。
- 报告 docs/frame-editor-baseline.md：编辑器戴头显 NoMask 回放的运行时丢帧、GPU 与主线程时间，FrameLog 开关各两轮。比较帧率改动前读。
- 报告 docs/frame-exe-baseline.md：exe 戴头显两条件完整段的丢帧、GPU 时间与归因，编辑器与 exe 之差。比较帧率改动或减负前读。
- 报告 docs/frame-exe-rs1.md：renderScale 改为 1 后 exe 两条件完整段的丢帧、GPU 时间与每步帧数，原步进时钟与 12 步锁帧对比。比较帧率改动或改步进时钟前读。
- 报告 docs/replay-timing.md：编辑器戴头显时两条件的帧时与录制里箱子的更新间隔。做固定帧率或讨论回放卡顿前读。
- 报告 docs/observer-logs.md：已跑 12 人的观察者日志汇总与本机帧率对照。引用这些数字或改日志前读。
