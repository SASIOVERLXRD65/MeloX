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

## 本地模型开发检查点

09e76ab 的 VS MSBuild 已在 windows-2022 发布到 out，启动检查失败。8f0bb6b 延迟媒体组件初始化并扩充启动诊断。

Linux x64 Python 3.12 的独立数值回归，未集成到播放器。按 docs/audio/MOOD_MODEL.md 获取 Google YAMNet v1，归档 SHA256 be65f33dc14caf40e2044c71ebb2633d04deb059b6916eaa06a408e1070b018c。解包后由转换器强制校验 1.tflite。权重仅用于本地验证，未加入 Git。分发须携 MeloXShared/Playback/MeloXMood-LICENSE.txt、Google / TensorFlow Authors 署名及转换说明。保留 84–110 层卷积、全局平均池化与 132、271–276 七个 sigmoid 输出。版本 yamnet-v1-141fba1c-melox-1。

在仓库外的临时目录存放 1.tflite，设 WORK 为该目录绝对路径，仓库根执行

    python3 -m venv "$WORK/venv"
    "$WORK/venv/bin/python" -m pip install -r MeloXWindows/Inference/requirements.txt
    sh MeloXWindows/Tests/run.sh
    MeloXWindows/Tests/mood-check "$WORK/patches.bin"
    "$WORK/venv/bin/python" MeloXWindows/Inference/convert.py "$WORK/1.tflite" "$WORK/patches.bin" "$WORK/model.onnx"

本次 ONNX SHA256 3397fcc5fb9bc71ff325d399bf31aba7f1c3edec0fbba427bf62cbd0a7d2bda4。C++20 对照 MoodChecks.swift 六种采样率、三窗各两处频带、静音、取消、六类阈值与弱证据拒绝通过。ORT CPU 三窗有限，首窗七输出满足绝对误差小于 max(2e-7, 参考值 × 4%)，音乐分 0.00860667，低于 0.6。此输入应回退。尚需 Windows ORT 加载、版本化缓存、切歌中断、实链融合及性能验证。
