# Windows 独立开发交接

基线 d75e91ce7fd9e8d85cbdd44f420321d7a0df30c7，dev/windows-native。117be0f 初始矩阵，5ee0b86 第一版原生入口。git rev-parse HEAD 获取含文档提交号。仅开发测试，未签名。

## 复现

Windows 11 x64，VS 2022 WinUI 工具、Windows SDK 22621、.NET SDK 8.0.408。仓库根目录 VS Developer PowerShell 执行

    cd MeloXWindows
    msbuild App/MeloX.csproj -restore -t:Publish -p:Configuration=Release -p:Platform=x64 -p:PublishDir="$PWD/out/"
    ./Tests/signal.ps1
    ./out/MeloX.exe

添加本地音乐选 signal.wav，验证自动播放、暂停及再次播放，加入第二个合成文件验证切换。右键绿灯全屏，Esc 退出，双击拖动区域、切换按钮方向、关闭重开并核对位置。检查浅深色、禁用云母、缩放与键盘焦点。CI --smoke 检查窗口加载、三按钮和队列宽度，不能代替听音或 Win11 桌面验收。

Linux 根目录执行 sh MeloXWindows/Tests/run.sh。五档采样率各单双声道通过合成正弦旁路逐字节、启用后信号变化、有限采样峰值和无效格式拒绝。仅测试独立 C 核心，不涉及 Windows 音频链、true peak 或推理。

## 待办

阶段 A 未验收。先核实窗口边框、多屏位置、还原、系统菜单、贴靠、最小尺寸、高对比、英文、资源字典与动画，再对照 README 录屏。B 仅有本地系统播放器初步入口，尚无登录、在线服务、下载、缓存、进度与设备集成。C–E 均未验收，详见 FEATURE_PARITY.md。无签名、安装包、性能、长播或用户机器测试记录。
