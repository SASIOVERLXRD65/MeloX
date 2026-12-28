# Windows 11 x64 开发包验证

这是未签名开发构建。仅使用本仓库 dev/windows-native 指定运行的工件。检查 ZIP 的 SHA256 和对应源码提交。若系统策略不允许打开，停止并记录提示，不关闭系统保护。无需安装、管理员权限或 Apple 环境。

## 核对与启动

在 PowerShell 进入下载目录。确认压缩包名称与下面一致，解压至空目录，保持全部依赖文件相对位置。若文件已解压，可从第二段开始。

    Get-FileHash ./MeloX-x64-dev.zip -Algorithm SHA256
    Expand-Archive ./MeloX-x64-dev.zip -DestinationPath ./MeloX-dev

    Set-Location ./MeloX-dev
    Get-AuthenticodeSignature ./MeloX.exe
    $process = Start-Process ./MeloX.exe -PassThru

观察窗口与任务栏，关窗后核实退出码。

    $process.WaitForExit()
    $process.ExitCode

开发包通过系统 MediaPlayer 读取本地媒体。默认不含歌曲、凭据或模型。窗口按钮方位使用 LocalAppData 下 MeloX/right 文件。退出后可删除本次独立解压目录。不要删除其他客户端的数据目录。

## 合成测试与记录

仓库中的 MeloXWindows/Tests/signal.ps1 可生成一秒 WAV，仅在空测试目录执行，以免覆盖同名文件。使用 PORTING_HANDOFF.md 中的歌词示例。不要上传个人媒体、账号页面或日志中的本地路径。

|操作|通过条件|实测记录|
|---|---|---|
|三次冷启动、播放后关窗、Alt+F4|主界面可操作，关闭无残留进程，退出码为零|待测|
|拖标题栏、双击、调整边角、Alt+Space、Win+方向键|移动、系统菜单、贴靠、缩放可用，按钮热区不误拖|待测|
|交通灯换边后重开、最大化后 F11 再 Esc|方位保留，窗口状态正确，右键绿灯可进全屏|待测|
|主题和高对比、关闭云母、减少动态效果|正文、焦点、选中可辨，切换后无异常|待测|
|本地多选、拖动进度、暂停、音量、切歌|音量独立，播放时间与设备输出一致，末曲不重复推进|待测|
|同名文件、空文件、损坏文件、取消选择|不崩溃、不播放错误条目、可恢复|待测|
|加载示例歌词、暂停、点行回跳|暂停不继续滚动，跳转后字重与播放位置一致|待测|
|100/150/200% DPI 跨屏、高刷及普通机|记录大小、拖动区域、动画帧时间、CPU、GPU、工作集与启动时间|待测|

系统媒体键、端点切换、蓝牙、后台锁屏、睡眠恢复和八小时连续播放需在真实设备另行验收，记录实际时长和异常时间点。没有桌面、音频设备及素材授权时不做这些结论。
