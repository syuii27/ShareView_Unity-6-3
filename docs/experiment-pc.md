# 实验电脑的预检与验收

在实验电脑上经 Air Link 做帧率验收：核对设置，播两段回放并在后台录帧时，数据带回本机分析，约 30 分钟。标准见 docs/frame-rate.md，测法见 docs/frame-measure.md，本机结果见 docs/frame-airlink.md，实验电脑的结果与设置见 docs/frame-experiment-pc.md。

## 包
仓库外的 ShareViewBuilds/experiment-pc 与同名 zip：ShareView（发布版，录制已打包，不含日志）、Tools/frame-capture.ps1、Tools/experiment-pc 的三个 cmd，本文件复制为 README.txt。实验电脑要装有 Meta Horizon Link 与 NVIDIA 驱动。
发布版只带一段录制。录制 2 的包：复制 ShareView，把 ShareView_Data/StreamingAssets/RecordData 的四个 json 换成 Assets/RecordData/2 的，不动仓库里的录制；它的日志仍标 Record 1，按 sampleCount 3443 区分。

## 核对项
| 项 | 本机的值 | 在哪看 |
|---|---|---|
| Link 刷新率、渲染分辨率 | 72 Hz、4128×2208 | Link 应用里头显的图形设置 |
| 像素密度覆盖、编码分辨率、编码码率 | 0（自动） | Support\oculus-diagnostics 下的 OculusDebugTool.exe |
| Air Link 码率 | 固定 150 Mbps，两台相同 | 头显里 Air Link 的码率设置，HUD 照片里为 Fixed 150 Mbps |
| 显卡驱动 | RTX 3060，32.0.16.2114 | 设备管理器的显示适配器 |
| 显示器所接 | 核显 | 线插在主板还是独显上 |
| 后台程序 | 全关 | 任务管理器 |
| 网络 | 未记 | 电脑是否用网线、头显的 Wi-Fi 频段与离路由器多远 |

## 步骤
1. 右键 zip 全部解压缩到 C:\ShareViewTest（路径不能有空格），里面应有 ShareView、三个 cmd、frame-capture.ps1 与 README.txt。
2. 关掉浏览器、视频等后台程序（Air Link 下后台播放视频会成串丢帧），按核对项拍下各值；与本机不同的能改就改，驱动不改。
3. 戴头显，在快速设置里打开 Quest Link，开启 Air Link，选这台电脑，进入 Link 主页。
4. 双击 1-asw-off.cmd。ASW 是运行时补帧，介入后一半帧是合成的，数据作废；它会自己变回 auto，所以每次测前都关。窗口里 server: asw.Mode 下一行为 off 即可，按任意键关窗口。
5. 双击 2-start-capture.cmd，出现 Waiting up to 30 min 后保持窗口开着。
6. 双击 ShareView\ShareView.exe，录制窗口出现 capturing while ShareView 即开始录。
7. 戴头显看正前方，按右手柄 A 再按 B，播 NoMask（默认 12FPS、Record 1），约 5 分钟后黑屏显示 Ended；用手柄射线把遮罩改为 StarLine，录制不用改，再按 A、B 播第二段。中途不摘头显，没人戴会熄屏，那段作废。
8. 第二段黑屏后，头显继续戴着或拿在手里（放下会熄屏），双击 3-hud.cmd：它打开镜像窗口，依次切到 Link 信息、Link 详情、网络三页，每页用手机拍下镜像窗口，再在 cmd 窗口按任意键，最后自动关闭。
9. 关掉 ShareView 窗口。录制窗口收尾，有 ASW mode start=off end=off 一行才有效；出现 auto 就记下，不重测。
10. 把 C:\ShareViewTest\capture、C:\ShareViewTest\ShareView\ObserverLogs 与照片带回本机，用 Tools/frame-report.py 分析。

## 出问题
- cmd 提示找不到 OculusDebugToolCLI.exe：Link 装在别处，拍下带回。
- 头显里没有实验画面：确认 Air Link 已连、在 Link 主页，再启动 exe。
- 不达标就停，不在现场反复试。
