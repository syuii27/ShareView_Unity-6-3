# 运动补偿点的对比工具

## 用法
MotionCueDebug.cs 自己挂载，不改场景，只在编辑器与 Development Build 编译，不写 ObserverLogs。变体见 docs/motion-cue-designs.md。
接 Quest Link 进 Play，按右手柄辅助扳机进入，不用先按 A，回放 60 至 90 秒循环。A 下一个，B 上一个，食指扳机重放，再按辅助扳机退出，之后 A、B 照常。
正常回放中按辅助扳机被忽略。工具里按键盘 B 后，这次 Play 手柄不再显示。
右摇杆上下调 k（C 为长度系数），左右调门限，每档 1°，回中再推下一档，各变体分开记。按下摇杆切 B、C 定点常驻或 E 的显示方式。退出 Play 还原，改动写进 Console。
E 的空白区不在摇杆上：改 MotionCueDebug.cs 的 StarClearXDeg、StarClearYDeg（椭圆两个半轴的角度），存盘后在 Play 外重新编译。

## 观察要点
先每组约 30 秒看方向、明显度和是否闪，再挑 2 至 3 组各 3 至 5 分钟，休息后判断晕。分开留意操作者单独转、观察者单独转、两人同向转。头动时点随头部反向移动，与画面无关。比较时只变形式或只变形状。
