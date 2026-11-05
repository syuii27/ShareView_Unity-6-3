# 架构

## 目录
Assets/MirrorExamplesVR：Scripts 核心脚本，Tools 开发工具，Scenes/SceneVR-UnityDemo 核心场景，是唯一构建的场景。
XR Origin、主相机与 EventSystem 在 Samples 的预制体 Complete XR Origin Set Up 里，场景文件检索不到。
Tools/RecordDataVisualizer：录制质量检查（.NET 10），dotnet run --project Tools/RecordDataVisualizer -- [输入目录] [输出 HTML]；默认把 HTML 写进录制目录，要用第二个参数写到别处。

## 脚本
VRHostCameraControl.cs：相机、遮罩、点、回放、日志、箱体同步。ServerActionRecording.cs：录制与加载。VRCanvasHUD.cs：各模式入口与 A、B 键。
VRPlayerRig.cs 在 XR Origin 上读键盘：按住 A 时以 100°/s 转动它，对齐后留下偏差。
其余网络脚本与玩法来自 Mirror 示例，Local Replay 不运行玩法。
已知结构问题：Local Replay 写在网络客户端的路径上；VRCanvasHUD 靠约 70 行打分选主实例；MotionCueDebug 反射读写私有名字，改名要同步。

## 运行模式
Local Replay 不启动 Mirror，isServer、isClient 都为 false。进入与播放见 README，手柄键直接读设备。未播放时再按 A 回第 0 帧，播放中无效。点记录下拉框的选项也会播放（读场景，未运行）。
播放时隐藏手柄，播完恢复。播放中再按 B 从头开始，已采样的不写日志，手柄这次 Play 不再恢复。
实验只用 Local Replay，固定 13FPS，用 Windows exe 经 Quest Link 串流；头显算力不足，不用 Android 构建。帧率下拉框依次为 3、5、15、25、35、13FPS，默认索引 5。
遮罩下拉框依次为 NoMask、SimpleMask、FovOnly、PointOnly、FullMask、PointA、PointB，masktype 为 0、6、8、7、5、13、14，写进日志，不能改；1 至 4 是不可达的旧分支，9 至 12 不复用。

## 场景
VRHostCameraControl 与 ServerActionRecording 的主实例在 MainRoom/Interactables/Interactable Kinematic Torus，SubRoom 下的副本禁用。字段 Image_Mask1 对应 RawImage。
RightHand (Teleport Locomotion) 要在场景里启用，否则手柄点不了 UI，而 A、B 照常。
回放时主相机由记录驱动，TrackedPoseDriver 关闭。Sub Camera 在 CameraOffset 下，旋转跟参与者的头；FovOnly、PointOnly、FullMask、PointA、PointB 下位置为操作者位置加 (6.5, 0, 42)，其余遮罩不更新。
它在 SubRoom 里渲染，挖空椭圆后显示在主相机子 Canvas 的 RawImage 上：椭圆内是操作者视角，椭圆外随参与者转头。PointOnly、PointA、PointB 关闭 RawImage，只留点。

## 数据
录制写 Application.dataPath/RecordData，本地回放读 StreamingAssets/RecordData，一次放一段。两段在 Assets/RecordData/1、2，3776 与 3443 帧。
日志写到 Application.dataPath 上一级的 ObserverLogs：PaPosData_、PaRotData_、PaFrameIndex_、SessionMeta_。序号总是 Rec1，区分录制看 recordedFrameCount。联网回放写 RecordData/PaPosData.json 与 PaRotData.json。
PaPos 是操作者位置，PaRot 是 Sub Camera 的世界旋转，即参与者（观察者）朝向，含对齐。操作者转动在录制里，用 PaFrameIndex 对齐，两人差值可逐步算出。参与者位置不记录。playbackSpeed 约 0.867，回放比录制慢。
录制约 32% 的帧重复，插值要跳过，箱子按自身数据判断；20 个箱子结束时离开初始位置，循环或拼接会瞬移。
