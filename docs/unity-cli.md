# 用 Unity CLI 操作编辑器

## 安装
由用户做，换机后重做。
1. PowerShell 运行 irm https://unity.com/install.ps1 | iex，或 winget install Unity.CLI。找不到 unity 命令时，重开终端或 agent 所在的应用。
2. 运行 unity auth login，可选 unity analytics opt-out。
3. 在 Unity 打开本项目，Pipeline 包已写在 manifest 里；编辑器窗口要获得一次焦点才会解析新包。
验收：unity status 显示本项目 ready 与端口。

## 命令
在项目根目录运行，设 UNITY_NO_PAGER=1。
unity command：列分组；unity command <分组>：列组内命令。
unity command editor status：compiling、playMode 字段用于轮询。
unity command console status：compilationFailed 字段；unity command console get --level error --tail 10。
unity command script recompile，再轮询 unity command script recompile_status，结果为 idle、triggered、compiling、completed 或 up_to_date（无脚本改动）。completed 不代表通过，有错误时带 N error。编辑器不在前台也能发现脚本改动。
unity command editor.playmode start 与 stop，进入约 9 秒。
unity command capture game_view --max_resolution 960 --json：PNG 在 base64 字段，加 --source camera --camera "Sub Camera" 渲染指定相机，提示层要用 "Main Camera" 拍。不用 save_path，它按 Assets 解析，文件会被当作资产导入。
unity command script eval_file --file <绝对路径>.cs：代码放在项目之外，写成方法体，用 return 返回，结果在 result 字段，编译错误在 diagnostics 字段。代码里有字符串时不用 script eval，PowerShell 5.1 会弄乱引号。
unity command diagnostics get_performance：帧时间、draw call 与内存。
未验证：test list 与 test run。Pipeline 包的文档在 Library/PackageCache/com.unity.pipeline@*/Documentation~。

## 用 eval 驱动 Local Replay
进入：调 VRCanvasHUD 的 ButtonLocalReplay()，约 1 秒完成，它的 hostCamera 字段就是主实例。
切换：给 VRHostCameraControl 的私有字段 mask、dropdownfps 设 value（同当前值不触发），处理与界面操作相同，索引见 docs/architecture.md。
播放：PlaytheRecord()；IsReplayPlaying 表示是否在播，变 false 两帧后才存日志；私有字段 index 为当前帧号。
逐帧取样：迭代器本地函数交给 hostCamera.StartCoroutine，用 AppDomain.CurrentDomain.SetData 存结果。把 index 设为帧数减 3 可快速到结尾，这样的日志只作测试。
simulate_key 返回成功但应用无反应，用上面的方法。
模拟摇杆：AddDevice("XRSimulatedController")，设 usage，QueueDeltaStateEvent，不经 InputDevices。

## 注意
eval 在编辑器内执行任意 C#，令牌在 Library/Pipeline/.unity-pipeline-port，操作约束见 AGENTS.md。超时只管编译，代码在主线程运行，避免无上限循环。
退出 Play 后场景可能被标为已修改，值是右手柄射线与几块 Canvas 的运行时设置，不要保存。
agent 驱动回放在 ObserverLogs 生成的文件是测试产物，在报告中列出。不触发录制与同步，它们会写 RecordData。
