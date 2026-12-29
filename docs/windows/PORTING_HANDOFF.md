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

## 播放、歌词、Interop 检查点

53ff2e8 为模型工具，1001ddb 加入进度、音量、歌词。播放时手动选择合法本地 LRC 或 YRC（每首单独绑定，退出清除）。示例可将下面一行 UTF-8 保存为 signal.yrc，配合 1 秒测试信号。点击行应跳回行首，两个字分别在前后半秒高亮。

    [0,1000](0,500,0)测(500,500,0)试

当前歌词只实现基本行及词时间，仍缺翻译、罗马音、伪逐字、长音、弹簧、辉光、沉浸布局与拖动细节。进度从 PlaybackSession 读取，50 ms 刷新间隔尚未按显示器帧率优化。1001ddb 的 Windows Server 2022 runner 已通过原 C、C++ 和 .NET 歌词测试。

在 Windows 的 MeloXWindows 目录执行 ./Tests/domain.ps1（需 x64 clang 与 MSVC 链接器），Linux 从仓库根执行 sh MeloXWindows/Tests/domain.sh。Linux .NET 8.0.408 已用原 C 共享库通过九种参数配置、有限采样、原声旁路和低音改变信号检查。音频回调尚未集成。Windows App SDK 使用包内 Microsoft 软件许可，已用于开发测试，正式分发前另核可再分发文件及通知。

### .NET 推理验证

在上面的转换步骤之后进入 MeloXWindows，从已固定 .NET SDK 的目录运行

    dotnet run --project Tests/Mood -- "$WORK/model.onnx" "$WORK/patches.bin"

Mood/LocalModel.cs 使用 Microsoft.ML.OnnxRuntime 1.23.2 CPU（MIT，分发保留 LICENSE 和 ThirdPartyNotices.txt）。只接受指定模型 SHA256，按版本和数值歌曲 ID 在会话内保存最多 256 组分数。默认关闭，缺模型或无效文件不开放入口。以信号测试 Linux x64 三窗首次 PredictAsync 单次 27.2 ms，不含预处理与加载，不能外推到 Windows。测试覆盖首窗七分、预先取消、命中与手动清空、默认关闭和模型缺失。尚缺实际切歌竞态、跨启动缓存、按账号生命周期销毁、数据从设备回调传入及决策回传。未打包模型或启用 UI。

## 首个通过启动检查的阶段 A 开发包

代码 SHA 5029f161edfab35672e2672171d22d01268afe3f。[Windows Server 2022 CI](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52252844448) 通过 C 10 组格式、C++ 六种输入率、.NET LRC/YRC/定位及九种 DSP 参数原生调用、VS MSBuild x64 发布目录生成、MeloX.exe --smoke 加载窗口、三按钮、队列宽度和进程正常退出。使用 CI 实际入口，未触发媒体设备。前序启动失败依次修复画刷资源缺失、桌面高对比事件订阅异常、关闭时失焦访问已销毁的系统材质。高对比在激活或主题变化时更新，前台即时性待测。

[开发工件](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52252844448/artifacts/18032912191) 仅保留两天。MeloX-x64-dev.zip 共 67,895,558 字节，下载复核 SHA256 00aff5bb996681b1a677e31d17d6ae3fbe919f211c5ab5801689b5d317a59655，unzip -tq 无错误，主程序 PE32+ x86-64 GUI。无应用签名步骤，非安装器。实际入口、设备与画面对照见 [验证步骤](VERIFY_X64.md) 和 [视觉审计](VISUAL_REVIEW.md)。

下一门槛是 Windows 11 x64 桌面手动验证交通灯、全屏、DPI、键盘、重启位置、合成 WAV + YRC，完善原版侧栏与窗口行为。当前未获用户机器实测授权。此后再进入完整账号、在线播放、双 deck、效果链集成与安装验收。未合并或创建发行版。

## 阶段 B 第一批交接

阶段 A 的 CI 验收与开发包已确认，从 30b489d 接续。3d5e167 网络服务，5a1c585 原生 UI、媒体、DPAPI 和测试，d275155 修复专辑响应的重复字段，bb0849ce6566273adbc4f2ba36ff798c7408b313 为本次构建。仅 dev/windows-native。没有正式发布、签名或改动 Apple 工程。当前文档提交号通过 git rev-parse HEAD 查询。

[第一轮](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52254384422) 确认窗口与队列成功，但媒体失败。[第二轮](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52254960529) 在 Windows Server 2022 x64 上编译 0 警告 0 错误，原 DSP 数值、九种 ABI 参数、歌词、情绪前端、服务权限拒绝测试均通过。发布目录启动应用后，检查了目录切换、DPAPI 队列文件、重排、恢复、删除和音量，真实网易云专辑渲染 30 行，正常退出。音频探针独立记录，CI 绿色不代表播放通过。合成单声道 48 kHz WAV 经系统转码到 16 kHz 产生 32082 字节，AudioRender 设备数 0，MediaPlayer 播放失败 SourceNotSupported 0xC00D36FA，无时钟推进。没有确认唯一失败原因。

匿名实测仅请求元数据和未使用的二维码密钥。歌曲 30、推荐歌单 30、首个推荐歌单曲目 10、专辑 30 及首张 9 首、歌手 10 及首位 33 首、搜索歌单 10、播客一次 0 后续 30 及节目 50。结果随服务端变化，不作为固定断言。未读取用户凭据、请求受保护音乐、授权真实登录或写收藏。QRCoder 1.6.0 及 System.Security.Cryptography.ProtectedData 8.0.0 均为 MIT，正式交付前携带通知。

[CI 开发 ZIP](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52254960529/artifacts/18034090866) 保留两天，私有保存副本 MeloX-x64-B1.zip 共 68,238,213 字节，SHA256 678e90a4ad2dd7bd093525f41ed563bd98c7a5400c5844424a0cfd0dc86ee704。下载校验通过，PE32+ GUI x86-64，未签名，无安装器。与 A 包分开解压。

按 [阶段 B 验证步骤](VERIFY_X64.md) 在有音频输出的 Windows 11 上先测本地 WAV、进度、SMTC，再由本人在本机扫码，验证会话重启、每日推荐、个人歌单、收藏回读、合法在线播放和退出清理。不要发送凭据或媒体。后续补齐分页、搜索联想、智能队列与循环、下载和缓存、系统设备及迷你播放器。详见 [功能对照](FEATURE_PARITY.md)。音效和模型未进入本次播放链。

## B2 与 C 首轮交接

从 B1 留档 1fdfcf2 接续。f45d8c1 歌单及下载服务，b912a81 批量下载与目录 UI，211a293 沉浸和迷你播放器、歌词时间轴及原生视图检查，70aad5b6d01667ea7b51e1c169b0a76d19d27e0c 修复首轮截图中紧凑视图被裁与歌词位置问题。最新文档提交用 git rev-parse HEAD 查询。仅 dev/windows-native。

[Windows CI 复测](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52257191006) 构建 0 警告 0 错误。服务拒绝、模拟授权、合成文件校验、取消及保留旧文件通过，未使用真实歌曲。歌词字素、长音脉冲、间奏、近邻对齐、时间回跳、F11 对应 presenter 与紧凑模式还原、DPAPI 队列及原音效回归通过。真实匿名目录显示 30 张专辑。两张原生图已查看，详见 VISUAL_REVIEW.md。系统音频输出端点仍为 0；WAV 转码 32082 字节，播放 SourceNotSupported 0xC00D36FA，时钟未推进。没有为该限制重复构建。个人账号、真实歌单写入、授权下载、在线音频、听感和媒体键均未验收。

[开发包](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52257191006/artifacts/18033364775) 私有副本 MeloX-x64-B2.zip，68,271,210 字节，SHA256 2a5bfdfe9abc75986abc1224ee7ed1a74afd982f68d4cf782d779fc4db6acf24。下载复核校验和、ZIP 完整性与 PE32+ x86-64 GUI 通过。未签名，不含测试音频或任何用户账号。命令见 VERIFY_X64.md。与 B1 分开解压，使用相同 Windows 用户时共享本机 MeloX 状态。

下一批先处理下载索引与文件更新的一致性、断点续传和容量策略、会话过期后的显式重试、真实授权歌单结果回读，补齐智能队列及搜索联想。视觉优先完善长列表焦点居中、专辑取色、桌面歌词与转场。再推进双 deck 和实时效果链。无设备时继续使用合成信号和时间轴测试，不将帧率、播放端点或真实账号标记为通过。

## C1 长歌词焦点检查点

基于 056293c，构建提交 9afd5ae167a27daaa21138d99e41b0c3929525b8，独立分支 dev/windows-native。只改 Windows 歌词和视图交互，无新依赖。文档提交可用 git rev-parse HEAD 查询。

[一次 Windows Server 2022 CI](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52258507432) 通过，0 警告 0 错误。Linux 和 Windows 的 .NET 测试均覆盖行高、边界、手动保持、回跳、反向及减动态。使用 48 行自写歌词，在 1024×768 WinUI 客户区测得 24.4 秒双语行剩余偏差 0.3 DIP，调用浏览保持后 25.1 秒偏差 72.8 DIP，主动恢复并减动态回跳至 9.25 秒后为 0.0 DIP。这是单次程序化定位，未模拟真实鼠标和触控，未测帧率。系统报告 0 个音频端点，合成 WAV 播放仍返回 0xC00D36FA。本人登录、设备播放与音画同步未验收。

[未签名 x64 工件](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52258507432/artifacts/18033394738) 保存为 MeloX-x64-C1.zip，68,275,630 字节。实测 SHA256 5feef7495096cb44d48a4a2e19dc5271d7690af5a2633cf2bcdace3f0eea1735，ZIP 完整性和 PE32+ x86-64 GUI 已确认。复现见 VERIFY_X64.md 的 C1 小节。

下一步仅沿阶段 C 继续。先修复首尾硬裁切，加入边缘渐隐及遮罩安全区。然后验证触控惯性、滚轮、窗口缩放和焦点设置持久化，补齐侧栏与沉浸视图可打断转场。未启动阶段 D 或 E。

## C2 扫码与首页恢复点
- 从 9c9ae5f 恢复。登录 cbd1b91、b666239，首页 d80022a，后续模板与 CI 在本节同一提交。Apple 基线 d75e91c 保持不动。
- 核对 youshen2/MeloX v0.6.0_mac (8dc1142) 到 v0.6.1_mac (0b5ee73) 的 35060e8。NeteaseLoginSession 改用 type=3 和 login?codekey，兼容 data.unikey。QRSignInView 无差异，NeteaseAPI 的变更与扫码无关。C1 已用新协议。用户看到旧“扫码未完成”说明出现未知状态码，现无法确定实际回包。新代码区分状态、会话和账号校验错误，支持刷新。授权后资料请求短暂失败只重试资料，不重用授权码。
- dotnet run --project Tests/Services 在 MeloXWindows 下验证合成响应。Windows 工作流用两个进程和独立临时目录测试 PrivateStore。真实手机确认、重启登录态待测，只收集非敏感阶段提示，不记录二维码或凭据。
- 本次仅测首页、窄窗、不透明和搜索，--smoke 保留合成队列恢复，跳过无端点设备播放及在线元数据。心动和漫游尚未接入。Mac 源码对照及差异见 VISUAL_REVIEW.md。

### C2 验证归档
- b1d718f 首次编译后启动失败，ChromeButton 资源缺失。改用内嵌模板后 34379ee31ca9ebc531f8cf80cc3e09cadc97bf46 在 https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52299283107 通过 x64 发布目录构建、实际启动、四张 XAML 截图、跨进程 DPAPI 合成账号和队列恢复、歌词及 DSP/情绪输入契约。没有真实账号或音频端点验收。
- MeloX-x64-C2.zip 原始 CI 包 SHA256 14ada020a713ada8fe6dedbb732723505996cac2d07b7126258d0c8bce89a02b，已验 ZIP 完整性和 PE x64。解压后运行 MeloX.exe。未签名开发包，无正式发布。
- 后续源码 d69504b24e5f5fa90615cfdd1bd54dbb1be4e57c 仅本地 C# 类型检查通过，未打入上包。节约构建次数，合并至下次截图验收。复测从 MeloXWindows 执行 msbuild App/MeloX.csproj -restore -t:Publish -p:Configuration=Release -p:Platform=x64 -p:PublishDir="/workspace/MeloX/out/"，再执行 ./Tests/signal.ps1 和 Start-Process ./out/MeloX.exe -ArgumentList '--smoke' -Wait，检查 smoke.ok 和 visual-check。
- 下一步按 VISUAL_REVIEW 复核缺字、选中项、搜索留白、浮条材质与多 DPI，再核验本人在手机授权后重启，按脱敏错误定位。保留 C1 回退点 9c9ae5f。

### C3 恢复点
- dev/windows-native 构建 f5af17641e74859e527c2d1f756360e71675804d。包括 d69504b。沿用 C2 命令，--smoke 仅合成数据。Windows CI 52300721218 一次通过，实测范围见 VISUAL_REVIEW.md。DPAPI 跨进程测试与既有服务、歌词、DSP 契约回归通过。无真实手机扫码和音频端点测试。
- MeloX-x64-C3.zip SHA256 15ccb4f1610a149e57f311e2af83af71a7167f7cd7e426e6c1827081c57fcb77。C3-views.zip SHA256 9272e9ac8860bea3402a681f6bf8b3913665c407d4edc56da88b2f57d08a2811。均验压缩包和 CI 摘要，主程序为 x64，未签名。无新运行库。
- 下轮优先按 glass-probe/README.md 在独立 Windows 进程跑公开 GPU 材质验证。当前采样为事件驱动的降采样 CPU 近似，合成层动效独立；不使用私有 ABI。先补稳态截图与动效采样，再判定能否替换。保留 C2 回退点。

### C4 光学切片构建
基线 7e31692。按 C2 命令发布到 MeloXWindows/out 后从 MeloXWindows 运行 ./Optics/build.ps1（x64 clang++、Windows SDK fxc），再运行 ./Tests/signal.ps1 和 out/MeloX.exe --smoke。编译 D3D11 DLL 与着色器、复制 NOTICE 及 Apache 2.0。缺少组件退回 C3。设置可关闭播放条折射或全部材质。Tests/GlassLab 是单独的 Win2D 1.3.2 实验，发布到 lab，禁止复制至 out。无外部桌面采集。
参考 MeloX-Third/MeloX-Windows 8305396b023a81bac8d2f6fe6a2bcb36f5b0dab8 的 GLASS_PORT.md、MeloXGlassOptics、MeloXLayerBackdrop、MeloXGlassDecoration、PublicInteractiveHighlight、MeloXMotion；数学来源 Kyant Backdrop 2.0.0，修改与原始声明在 Optics/NOTICE.txt。仅胶囊 SDF，未移植完整 G2 shapes。首页 RenderTargetBitmap 输入及回读仍有 CPU/显存传输。press/drag 以单指追踪，位置使用阻尼 .5 刚度 300 换算，复用 D3D 设备和同尺寸纹理并在关窗释放。

C4 交付提交 3bcec9747c065092d496db1329b63b5e5868d8eb，CI 52302627940 一次通过，实测与限制见 VISUAL_REVIEW.md。MeloX-x64-C4.zip SHA256 4d3ec3507ad9596e7cecd37df4ec5ef97559d2dc4d9034c6f136608463ca47fb。C4-views.zip SHA256 01394cfa3da923ed36a7c99eb05cbe7556d683d5acc5c32166d59dc82c348078。开发包有 x64 DLL、cso、许可证与声明，未合入 Win2D；额外含链接器产出的 .exp 和 .lib，正式打包前排除。下次先解决控制条透字和纹理上传读回成本，测断续滚动与关窗释放；勿将后续页面扩展当作已验收。登录、音频真机范围不变。

### C5 读回与可读性
基线 f0d6cb4，构建复用 C4 命令。移除首页 Mica，材质和主题切换改用自绘控件。App/GlassFilter.cs 在低分辨率预乘 BGRA 输入上先合成背景，再做带边缘邻域的双向三角滤波；HLSL 依据采样尺度校正折射和法线亮边，并约束内层亮度。单链串行，几何、滚动、素材版本与主题共同决定是否重采。Tests/Domain/GlassChecks.cs 验边缘填充、高低频分离、变尺寸和预热分配。Smoke 检查静止读回、主动换图后的位图和缓冲复用以及浅色搜索。仍有 WinRT 读回和调度成本。

C5 构建 8678525cb92dee2a7aa7949e7676abf8cf99156d，CI 52304163463 一次通过，测量详见 VISUAL_REVIEW.md。MeloX-x64-C5.zip SHA256 0f73722f25cb5dcc1825d00cc831015258488df6deebefccc1111f8869ebcef5，C5-views.zip SHA256 f4474155c338d73f26907df68c9d26ea20617dd04ad40c34084b32a1064e4084。已验 ZIP 和 x64 主程序，包内含着色器、DLL 和授权，排除导入库及独立实验。未签名。后续需补高 DPI、硬件输入与设备丢失验证，跟踪玻璃边缘细节、浮条外歌单标题截断、设置浮层与其他页面统一。真实扫码和音频设备状态不变。

### C6 沉浸播放恢复点
从 f185d40 开始，构建步骤沿用 C4。Stage.cs、Scene.cs、LyricDepth.cs、TransportMark.cs 为本次新增文件。DesktopNowPlayingLayout.swift（youshen2/MeloX 3ab37b7）给出 1200×768 参考尺寸、左四分之一中心和右半屏、214–308 封面、320–422 控制列，歌词对齐封面中心。MeloX-Third/MeloX-Windows 8305396 的 MeloXMotion.kt 给出进入 420/.86、退出 500/.90，换算弹簧周期，切换淡显 280 ms。播放图形为独立绘制的 Bézier 路径和圆角矩形，未用 SF Symbols 或预览媒体。
--smoke 使用原创月夜图案、内存 PNG 取色、自写歌词和临时队列。播放/暂停状态仅为验证图形切换。音量走 Transport，面板选择映射到原队列，故不调用 --signal。默认页、迷你、沉浸三处需逐图核查。

C6 应用 checkpoint 0297c1e，CI 52306293556。ZIP 5a7b4da0359afc137d61bb5494d8150bf63f907bb970c456f61c7200d3988381，C6-views.zip e908db2eb7f6764566dced52d5dd9db82c75ee7ee80a9dbf238287744242bf0b。截图和边界见 VISUAL_REVIEW.md。后续先做安装程序，再平滑邻行与铺满迷你材质。登录和音频真机待验。

### C6 当前用户安装包
基于 Windows 11 自带 .NET Framework 4.8、WPF、ZipArchive 和当前用户注册表，构建引用 Microsoft.NETFramework.ReferenceAssemblies.net48 1.0.3（仅编译，不重分发框架）。不使用私有 hook 或管理员权限，无静默安装参数。首次安装可选位置，每次创建独立 GUID 版本目录，完成校验才切换开始菜单与卸载项。卸载保留用户设置和修改过的文件，独立维护程序留在 %LocalAppData%/MeloX Setup。入口与权限见 Setup/Window.cs、Package.cs。
从干净工作区执行 C4 构建后在 MeloXWindows 目录用 Windows PowerShell -STA -File ./Setup/build.ps1，生成 Setup/obj/MeloX Setup.exe。Setup/verify.ps1 仅供临时 GitHub hosted Windows runner 的 UI Automation，可见确认安装、升级、应用 --smoke、卸载。开发版未签名。不可把预览到同一 payload 版本的升级当作跨版本数据迁移验收。

### C6 安装验收 aafa347
[Windows Server 2022 CI 52308671444](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52308671444) 通过。独立未签名 x64 MeloX Setup.exe SHA256 为 f706e23419cace9580c1ee922ed14bd609797adfc0deeb5ef225f81c725586d6。修复英文系统中文快捷方式乱码，改用 IShellLinkW / IPersistFile。
UI Automation 点击可见按钮，默认目录 C6-preview → C6（同一应用内容），验证 HKCU、中文快捷方式及目标、旧程序清理、安装目录启动 --smoke、卸载清理与合成设置、修改过的 LICENSE、额外文件保留。维护缓存保留。自选目录与真正跨版本迁移待验。
安装后焦点采样 DIP 0.8 → 82.6 → 0.0，玻璃 pills=4 reused=True scene=2 art=308.0。下一步平滑远行模糊并铺满迷你背景，再验 Windows 11 多 DPI、实际扫码、音频与高刷设备。

### C6.1 登录修复候选
C6 真机 8821，原版 NeteaseLoginSession.swift 与本端 type=3、codekey、轮询一致。匿名实测 dotnet run --project Tests/Services -- --qr-probe 创建成功、801。https://github.com/qier222/YesPlayMusic/issues/2493 记录同码要求切换方式，无法确定本次额外验证原因，不打开响应中的任意跳转，不模拟设备。用户主动选扫码或 +86 短信。短信字段参考 campanula-music/hana-music-api 的 src/modules/captcha_sent.ts 与 login_cellphone.ts，直接向网易云 HTTPS 提交，不经过第三方。服务是否接受本客户端、真实短信送达、手机授权与登录后重启仍待本人验证。无验证码、号码或错误原文日志。切换取消独立会话，核验账号后才保存。合成服务测试通过，Windows CI 待查。

### C7 登录安全检查（起点 74630db，当前提交见 git log -1 -- MeloXWindows/Services/Netease.cs）
C6.1 真机短信仍报 8821。参考 https://github.com/NeteaseCloudMusicApiEnhanced/api-enhanced/issues/4 的 60001 记录和 https://github.com/chaunsin/netease-cloud-music/issues/26 。仅允许逐字匹配记录中的无参数安全页，手动打开。未查到可核实的第三方授权回调，浏览器处理后仍须重新登录。HTTP 4xx 不再自动轮询。Linux SDK 8.0.408 在 MeloXWindows 运行 dotnet run --project Tests/Services 通过，包括合成拒绝、链接、取消、恢复。Windows CI 待查。真机待验：扫码或短信遇到验证时检查停止请求、打开、取消、返回手动重试，成功后重启核对同一账号并退出。不记录验证码、二维码、响应或 Cookie。

### C7 内容页（接续 6094b74）
已看三张手机和五张桌面参考。首页双卡和实取歌单、云村热播仅按服务标题和 songData 呈现。音乐跳转发现，播客和云盘为首屏。发现分类、响应式卡片、收藏页本地过滤（首 100 首）。来源见 MeloXDesktop/Core/Networking/NeteaseAPI.swift、MeloX/Core/Networking/NeteaseAPI+Home.swift。Tests/Services 合成元数据通过。Windows Smoke 新增 discovery、library 和搜索断言，待看 CI；真实账号数据未验。

### C7 播放和歌词（接续 33a4d85）
登录检查点 6094b74 Windows CI 52353559791 已通过。当前 Linux SDK 8.0.408 运行 sh Tests/domain.sh、dotnet run --project Tests/Services，覆盖九模式独立 DSP、逐字间隙与回跳、流音质降档标示。WinUI 仍由 MediaPlayer 直接播放，DSP 未串入，尚不能断言听感改善。队列自动连播为当前会话开关，自动过渡未接入。远行仍为缩放栅格近似，已加强切换后失效检查；网络封面取色与歌词独立加载。

### C7 图标及升级（接续 5945819）
python MeloXWindows/Setup/icon.py 原样打包 Desktop 的 16/32/64/128/256 PNG；identify 已验证五档。Windows 流程改用已发布 C6（固定 SHA256）→ C7-preview-x64，核对快捷方式、保留文件和卸载，从已安装程序执行 --smoke --signal。待核对结果。用户手动固定的任务栏图标、启动台缓存和 Windows 11 真机高 DPI 仍需现场检查。CI 仅构建测试。

### C7 截图复核修订（接续 fe1aef1）
33a4d85 的 Windows 首轮运行已定位到收藏页输入事件，见 VISUAL_REVIEW。改用同步输入、核对筛选结果 ID 和清空/移除。官网地址依据 MeloXShared/Account/NeteaseWebSignIn.swift 第 35 行，仅打开浏览器，不获取 Cookie。补 QRCoder 上游 v1.6.0 MIT 文本。C6 升级校验改为 curl.exe 限时下载，SHA256 不变。复现和真机边界见 VERIFY_X64。待核对修订后的 Windows 流程。

### C7 发布候选（接续 231a7e3）
CI 52355771046 通过，复核发现安装向导内容区另有旧手绘图标，改用原始 256 PNG。播放路径检查发现队列加歌后无选中项时点击播放会直接返回，现从首曲开始，--signal 强制断言选中且实例化播放器。批量操作与收藏筛选共用结果。Tests/Services 增加 302/400/401/403/429 拒绝分类，Linux 通过；8821 无匹配链接时仍能从固定官网入口手动检查。等待最终 Windows 执行与哈希复核。

### C7 已发布 · 2026-12-28
- 接续 74630db。6094b74 登录，33a4d85 内容，5945819 播放，fe1aef1 图标，231a7e3 筛选与官网，最终安装包源码 4ab3fe3ac5b7d8eed9da4e0e2679961e53a25e6d。后续仅临时发布、移除任务及文档。git rev-parse HEAD 查看交接提交。
- [Windows x64 未签名预发行](https://github.com/SASIOVERLXRD65/MeloX/releases/tag/windows-c7-test-20261228-4ab3fe3)，MeloX-Setup-x64.exe SHA256 50a7f3a986a4e853c1477ed88794095b54f6ecd8a2622c489d39a445dd664707。C6 保留。Windows CI 52356517920 通过，上传 52357348119 使用同一产物，上传后及公开下载均复核一致，70ede0f 移除一次性任务。
- Linux 在 MeloXWindows 下 dotnet run --project Tests/Services、sh Tests/domain.sh、sh Tests/run.sh 通过。Windows Server 2022 跨进程 DPAPI、已发布 C6 → C7、旧快捷方式、设置和外来文件保留、安装后启动、卸载通过。检查更新、卸载、首页、发现、收藏筛选、登录、焦点和队列原生截图。焦点误差 0.9 → 手动保持 82.6 → 回跳 0 DIP。
- 合成 WAV 转码 32082 字节，确认播放入口实际选择首曲并创建 MediaPlayer，但 AudioRender endpoints=0，SourceNotSupported 0xC00D36FA，未证实时钟推进或听感。不要把零端点当作真机故障根因。下一步依 VERIFY_X64 在有输出端点的 Windows 11 上核验播放、歌词、账号和 DPI。8821 的官网处理不提供自动授权；真人扫码和短信尚未通过验证。未接入实时 DSP、双 deck 智能过渡和完整模型推理，详见 FEATURE_PARITY。

### C8 音频切片一（起点 bbbea6e）
对照 vendor/AudioStreaming/Sources/AudioStreaming/Effects/Effects.swift 与 MeloDSP.c 保留 Graph、原预设、单写入和 32ms 平滑。Audio/WaveDeck.cs 对经典 PCM WAV 每次最多处理 20ms，按绝对帧计算时间，跳转重建 DSP 消除混响历史。Linux .NET 8.0.408 在 MeloXWindows 执行 sh Tests/domain.sh，5 采样率 × 1/2 声道 × 16/24 位，验证干声精确、湿声及重置、尾包、跳转、截断拒绝和稳态 15 个包无托管分配。此提交仅是处理层，下一步接入 WinRT 和安装测试。

### C8 音频切片二（接续 342daf0）
选择 WinRT MediaStreamSource 原生 PCM 入口，继续使用 MediaPlayer 的播放时钟、音量、设备和 SMTC。相比另建 WasapiOut 输出，不需另行维护第二套进度与媒体键。没有引入 NAudio。App/WaveSource.cs 把 MF 请求延后交给唯一生产线程，20ms 包、80ms 目标缓冲，最多 16 个在途请求，MF 取得独立浮点包；每包在生产线程分配，未声称系统全链路零分配。首次开启在左栏「本地音效」，下次打开支持的 WAV 时启用，临时原声对比与切换预设可实时调。其他文件保留原通道。音频自检仅使用内存合成信号。
开发机 dotnet 8.0.408 使用 WinUI 与 SDK 引用加空 InitializeComponent 进行 C# 类型检查，无错误。待 Windows --smoke --signal 以 MF MediaTranscoder 验证同一 DSP 源的原声差异与湿声变化，及 MediaPlayer 选择该源。仅部署 Setup/build.ps1 已包含 DSP DLL 的安装版本。升级测试基线切换到公开 C7。

### C8 歌词（接续 c370d18）
参考 Desktop LyricParser.swift 的 750ms 标注与 5s 原文匹配，新增 Annotation.cs，按顺序将 LRC 译文和罗马音映射至 YRC，缺失时补相邻去重的直接标注。逐字亮度前沿由媒体时间重算，超高行随当前行进度揭示，手动浏览优先。Tests/domain.sh 的跨时轴、单次归属、长句及既有测试通过。WinUI C# 类型检查通过，等待 Windows 截图。

### C8 沉浸队列与验收（接续 1aa0366）
音频 c370d18 Windows CI 52358641628 通过，C7 → C8，已安装入口选择 DSP，MF 输出 96000 帧，原声最大整数误差 0，深夜模式峰值 1070，相对差异 0.186。AudioRender endpoints=0，SourceNotSupported 0xC00D36FA，并未验证实际发声。队列改为独立 ItemsRepeater，复用时检查条目身份，新测试滚到第 75 项并检查当前选曲。新增真实音效对话框预设、强度及旁路切换断言。复现见 VERIFY_X64，等待 Windows 复核。

### C8 已发布 · 2026-12-28
- 最终代码 2dc43a879c4e9751950be548ad9aa8a627dd1651。[Windows x64 独立预发行](https://github.com/SASIOVERLXRD65/MeloX/releases/tag/windows-c8-test-20261228-2dc43a8) 未签名。MeloX-Setup-x64.exe SHA256 861e8cefa68be3959ccbaf584ec3d416f2615723b819207e57dba936ba2a261d。Windows CI 52359592180 通过，发布 52360536428 对原产物、附件和公开下载逐个验哈希，已移除临时工作流。git rev-parse HEAD 取得含记录提交。
- 从公开 C7 升级，已安装程序操作原生音效控件、MediaPlayer 选择 DSP 源、队列滚动及编辑断言、卸载保留文件通过。20 组格式与 DSP 测试通过。MF 离线对照 96000 帧，干声最大样本误差 0，湿声峰值 1070，差异 RMS / 原声 RMS 0.186；这是效果变化指标，不是音质评分。
- runner 无输出端点，SourceNotSupported 0xC00D36FA，无时钟推进。下次优先在有端点的 Windows 11 打开「本地音效」运行合成自检，再核验真实停播、拖动、设备切换和稳定性。不重复在无设备 CI 试播。尚需解决非 PCM WAV 音源接入、实时自适应、双 deck、模型和真机登录等差距。详细步骤见 VERIFY_X64。

### C9 解码检查点（起点 5fed82d）
Audio/LocalReader.cpp 与 LocalReader.cs 使用 Windows MFCreateFile、IMFSourceReader；只打开本地路径，协商浮点或整数 PCM，检查真实格式，保留未读样本，定位丢弃前导帧。WaveDeck 复用 C8 的 20ms 包与原 C DSP。此提交尚未集成安装器或验证 Windows 解码；下一步生成测试文件并接入安装后 --smoke --signal。

### C9 本地入口（接续 49ace21）
启用本地音效后 .flac/.mp3/.m4a/.aac 进入同一 WaveSource，不支持则保留 MediaPlayer 直接播放。仅在 Windows 本地文件路径启用，在线流不改变。Tests/Codecs/generate.py 用自制 330 → 770 Hz WAV 与 FFmpeg 生成三种短样本，未引入 FFmpeg 运行库。Linux sh Tests/domain.sh 的 C8 回归通过，WinUI SDK C# 类型检查通过。Windows 需实测安装程序内的媒体源选择、PCM 规格、旁路/湿声差异、定位、错误处理与 C8 升级，尚未发布。

C9 初测 52361591289：公开 C8 升级成功，MP3 44100Hz 双声道 32 位，90480 帧，定位 771/333Hz 并选择 DSP。随后应用退出，旧测试未留退出码，未发布。将原生解码及独占重开前移至 Tests/domain.ps1，安装验证分开记录每项解码、选择与停止；增加冒烟进程失败日志。分离媒体切换期间的空源状态，保留解码器 MTA 生存期。

### C9 已发布（源码 87df06de31cf73f478fe717fa752954924d7f6fd）
[未签名 Windows 11 x64 预发行安装包](https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c9-test-20261228-87df06d/MeloX-Setup-x64.exe) · [Windows CI](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52362870682) · [原包转存与公开下载复验](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52405104456)。artifact 18078202311，ZIP SHA256 55d25a4db5b71eb0ce8235025cce2e38511a40cef59928b386277b3387341425。EXE SHA256 a14d0215532176303d186aa4c771582d4bc3a0371d41a9376546a6bc0d4d45ba。未重编译，一次性工作流已移除。

合成 MP3 44100 Hz 双声道 90480 帧，M4A/AAC 48000 Hz 双声道和 FLAC 48000 Hz 单声道各 96000 帧，均输出 32 位 PCM，跳转前后频率定位与效果差异通过。20 种 WAV 原声旁路逐位一致。安装版三种压缩样本均完成队列选曲和停止，初测退出未再现，根因未定。C8 升级、启动、卸载保留设置通过。

AudioRender 端点为 0，SourceNotSupported 0xC00D36FA，时钟未推进。待本人暂停后点「播放两秒合成音并自检」，启用本地音效并重新打开合法本地文件检查听感、暂停、拖动、连续切歌。裸 AAC 未测。在线仍走 MediaPlayer 直放，未接入 DSP。真实网易云扫码、短信 8821 未验，网页登录不会自动授权。后续等真机反馈。

### C10 登录检查点（起点 93469a0）
对照 MeloXShared/Account/NeteaseWebSignIn.swift、NeteaseLoginSession.swift。未找到可用的网易云第三方 OAuth 回调，外部浏览器登录不能传入。账号页与 8821 界面改为「应用内网页登录」，仅登录部分使用 WebView2 独立 InPrivate 配置。用户在 music.163.com 完成登录后主动点击「确认登录 MeloX」，仅取本页适用于核验接口的 MUSIC_U 和 __csrf，网易云核验通过后沿用 DPAPI 保存。取消或离开关闭页面，退出沿用本地删除。无脚本注入、无外部浏览器读取。需安装 WebView2 Runtime，依赖官网允许嵌入登录。离线合成核验和恢复通过，待 Windows 安装测试及真人确认。

### C10 已发布（6919df7f1d08864e9ec8bbf8f12c9c22ffbda324）
首次 52410815817 升级通过，末段 CoreUIComponents.dll 0xc0000602。改成先解除 WebView2 事件再关闭并移出控件，根因未定。[Windows CI](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52411548791) 全通过。安装版在账号入口调用相同登录处理程序，离线启动 InPrivate、放入已过期合成会话、确认拒绝并取消，记录 private-web-empty-cancel=ok。合成服务核验、恢复、跨进程 DPAPI、C9 升级、启动退出、卸载保留设置通过。未自动操作真实官网，不能据此确认真人登录或 8821 已解决。待真机点「应用内网页登录」在内页完成登录并点「确认登录 MeloX」，检查账号、重启恢复与退出。
[原包及公开下载复验](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52412127261) · [未签名 x64 EXE](https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c10-test-20261229-6919df7/MeloX-Setup-x64.exe) SHA256 c6fb546c2694bf58f35ecf19855f5ced26309d860f86bee4c6c62093208e4636

### C11 · 76bf6af77a6f37d4e8f2351f8207bf79fd903655
[六张安装版截图](c11/) 对照 iOS 首页、发现和音乐库。保留桌面侧栏、浮动播放器及 C10 登录。新分段条、渐变卡、推荐计数、搜索和标题菜单、按钮弹簧反馈、节能时关闭页面淡入。私信跳官网，账号用通用头像。合成样本无远程专辑图，收藏仍最多 100 首。动画交给系统合成器，不设固定帧率。宽窄窗口 100% 缩放已看图，多 DPI、高刷帧时间、长列表滚动、真实账号数据和登录仍待真机。未改播放器展开及歌词动画。
[Windows CI](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52417303553) 搜索过滤、动效、C10 升级、卸载通过。[公开下载校验](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52417965199) · [未签名 EXE](https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c11-test-20261229-76bf6af/MeloX-Setup-x64.exe) SHA256 e9b4b2d5723d6871fe585f39487a3f2df594626ed039186f1e2c436ae229b999

### C12 转场与公开歌单检查点（播放器 3be100b）
参考 DesktopNowPlayingReverseMotion.swift 的 480ms 封面缩放、180ms 淡入和队列切换弹簧。窗口 presenter 尺寸由系统设置，动画只作用于内容。保留首页/发现及音乐库搜索状态。歌词滚动使用 Stopwatch，超时不按帧数。左下角「登录」。匿名推荐与排行榜改读 music.163.com 的公开 JSON，首页、搜索、发现共用受限封面地址与失败提示。服务项目 dotnet run --project Tests/Services -- --public-playlists 实测匿名推荐 12、榜单 66 个不同封面 URL。抽查公网 CDN 有 503，未打包第三方图片。安装版 --smoke --signal --public-playlists 另记 Windows 实际解码数，至少两张才截 public-home。无音乐请求。

### C12 已发布 · fbb30f9b54d76f48041248418256fef62d188c23
最新要求覆盖左下角改字。删除侧栏底部登录，点右上角头像进入原 C10 登录页，登录后用核验返回头像，菜单提供歌单与退出。播放栏当前封面为 36 DIP 圆角方形，缺图用自绘月景。[合成截图](c12/)。
[Windows CI](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52419654748) 安装版头像调用、私密空会话、封面尺寸、音乐库 F11 反向恢复、队列操作、C11 升级与卸载通过。公开推荐 12 项，检测到两张不同封面完成解码后截图，未将第三方图提交到源码。歌词焦点误差前进 0.9 DIP，反向约 0。759ms 观察到 25 次 Rendering 回调，并非屏幕帧率。高刷、真实曲目听感、真人头像和 8821 未验。系统窗口边界仍由 presenter 切换，自动过渡未接入。
[下载校验](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52420340194) [未签名安装包](https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c12-test-20261229-fbb30f9/MeloX-Setup-x64.exe) SHA256 223d93acaf985901ff4268daa9caf442643d2941068f67ed554a0087509b7d82

### C13 · 886312da75ee674e7e5ff3dded2b849ee764e64d
[Windows 测试](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52421853481) · [公开下载校验](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52422689373) · [未签名 x64 安装包](https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c13-test-20261229-886312d/MeloX-Setup-x64.exe) SHA256 ed51f3dbf5a8f299e105a9d497a8bcb4830ae0d38f6cb43faf04a6059d0395eb

C12 首页实拍中残留的是 CI 合成 WAV 探测错误。无证据说明用户设备也有同一故障。C13 保留官网明确赋予音乐子域的会话范围，host-only 不扩权，旧版如已丢失范围无法推断。模拟播放地址、拒绝、试听、超时、会话范围通过。安装版在 127.0.0.1 提供自制 MP3，MediaSource 打开 2.10 秒、两次 GET，队列选择。AudioRender=0，未观察到暂停，播放时钟未验证，0xC00D36FA。不能推断真实在线播放、登录 8821 或设备听感通过，未请求受保护音频。
歌单封面按视口加载，4 路并发、24 MiB/64 项内存缓存、14 秒期限、临时错误重试一次。实拍公开推荐 12 项、截图前解码 6 张。侧栏行距随高度，头像入口与空私密窗口、C12 升级及卸载已测。私密窗口测试未导航到真实登录页。下一步等待用户真机错误提示或设备自检结果，不收集凭据。

### C14 输出与登录检查点（基线 86191e0）
对照 NeteaseLoginSession.swift 和 AudioPlaybackEngine.swift。AudioRoute.cs 在本地音效中提供本次进程的播放器端点，WaveProbe 同路自检，断开选中设备时暂停并恢复默认。头像菜单仅说明音乐请求是否有适用会话，不推断曲目授权。服务模拟范围检查与跨平台类型检查通过，仍待 Windows、真实设备断连和真人权限确认。

### C14 首页和曲目集合（接续 829623a）
对照 HomeView、MusicReleasesView、PodcastHomeView、ExploreView、LibrarySongsView、PlaylistDetailView 与 DesktopPlaylistDetailView。HomeSections.cs 为推荐、新歌分地区、精选播客、云盘分页保存分段及滚动，Discovery.cs 13 分类与按类标题，CollectionView.cs/Services/Collections.cs 按 ID 顺序每批 100，收藏全量搜索、歌单整单与一次性随机队列。实测公开新歌 100、播客 10、推荐 12、榜单 66，仅元数据。合成 247 项缺 1、乱序、取消和第 245 项搜索通过。未验登录云盘/收藏、超大列表性能和整单实际音频。先本地提交，合并本轮余下改动一起推送 Windows CI。

### C14 私信与安装验收准备
对照 MeloX/Core/Networking/NeteaseSocialAPI.swift 和 Core/Models/Social/PrivateMessageModels.swift，App/Messages.cs、Services/Messages.cs 通过已有会话只读列表及历史，首次 time=0，离页清空，不发送、不落盘。合成双向消息、损坏载荷、服务测试及 Linux 上 Windows 引用类型检查通过。Smoke 增加四分段、榜单、访客私信、205 首乱序歌单末页、收藏搜索，Setup/verify.ps1 使用 C13 正式测试包升级。待 Windows CI 和真实用户授权验证。

### C14 已发布 windows-c14-test-20261229-23fc60e
源 23fc60e3952026d4b6c487b78d89df4320d8c47a，CI 52425515420，转存 52426176781，公开 EXE SHA256 d79d4e2085168740d9b1184a5c286b181c43b8a0f40b14a41f340f52610366b4。安装版 C13 升级、页面操作和卸载通过。公开歌单 12，截图时 5 个封面解码；其他新页为合成或访客状态。AudioRender=0，本机合成 HTTP MP3 打开 2.10 秒，active=False、pauseObserved=False。真人登录、私信/云盘、授权播放、声音及高刷保持待验。

### C15 识曲与歌词（C14 后）
对照 MeloXDesktop/Features/SongRecognition/{NeteaseAudioFingerprintGenerator,SongRecognitionAudioRecorder}.swift 与 MeloX/Core/Networking/NeteaseAPI.swift。右上波形进入 App/Recognition.cs，每次确认之后才启动麦克风，约 6 秒 8 kHz 16 bit 单声道，内存 WAV 转 float。App/Fingerprint.cs 使用独立 InPrivate WebView2 加载本地 MIT 指纹运行时，CSP 限制联网，离页取消，Services/Match.cs 仅将指纹和参数交网易云，不带用户会话、不跟随跳转。未接入系统录音或连续模式。音效仍在侧栏。对照 Features/Player/DesktopSynchronizedLyricText.swift，长音按实际音节全程渐亮，修复减少动画时迷你歌词停止更新。合成扫频指纹本地 JS、候选解析、空与错误、Windows 类型检查、歌词时钟及 DSP 本地测试通过。安装版测试仅调用入口与离线指纹，不开麦、不提交指纹，真机麦克风、实际匹配和高刷待验。

52426597632 安装版生成空指纹，失败退出时另见 CoreUI 0xc0000602（因果未确认）。离线 Chromium 复现原版 afp.js 的 new Function 绑定在 wasm-unsafe-eval 下 UnboundTypeError；仅在本地空文档允许脚本动态绑定，default-src none，禁用外部导航、弹窗及宿主对象，登录页策略不变。同一 48,000 点 16 位扫频在 Chromium 得到 512 字符 Base64。重测安装版，未降低非空指纹断言。

### 已验收的 C15 测试构建 windows-c15-test-20261229-2507e2a
源码 2507e2aebb3691f9f50cc08c721ebe14115daa46，Windows CI 52427292148，转存 52428022091。公开安装器 https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c15-test-20261229-2507e2a/MeloX-Setup-x64.exe ，SHA256 50a4b86ad38b95f1192549c303e5e118e699548f8526bbda2375f8d04025a41f。已验证 C14 升级、波形自动化点击、offline-fingerprint=ok、卸载，未再见 CoreUI 异常。匿名歌单 12、截图已解码 6；AudioRender=0，合成 MP3 打开 2.10s，未确认暂停或实际出声。真人验证见 VERIFY_X64.md。后续优先授权流与解码输出诊断、在线 DSP 与双 deck 的边界；不要在 CI 使用真实凭据、用户录音或版权音乐。

### C16 曲库与播放信息（接续 ac3cf15）
只对照私密参考，不收录任何用户内容。MeloX/Core/Library/LibraryStore.swift:223,299,792、Core/Networking/NeteaseAPI.swift:681 和 Features/Library/LibrarySongsView.swift 为收藏顺序依据。Services/Collections.cs 优先按喜欢歌单 trackIds，缺失时回退原接口，反序在分页前执行并记忆。LibraryRows.cs 的歌单封面、数量、搜索、整行打开；仅本人非系统歌单可在更多菜单确认删除。DesktopLocalLibraryView / LocalMusicArtworkView 对应 LocalMusic.cs，Windows 文件和文件夹导入、属性与缩略图、搜索排序、DPAPI 路径索引。移除不删除文件。仅移植歌曲列表。Stage.cs 随高度下移进度条；MusicQuality.swift 对应真实返回档位胶囊，详细规格仅在主动打开详情时展示。Linux 类型检查和合成服务测试通过。Windows 验收使用自制月夜图、合成音频及编写的 ID3，关闭公开歌单联网截图。待验真实私密账户、不同本地编解码器、DPI。

C16 首轮 52453926809 在搜索文本变化事件之前断言失败，Windows 截图发现系统缩略图未返回封面。LibrarySmoke 改为等待搜索结果并验第一行实际解码。Audio/EmbeddedArt.cs 按长度边界读取 ID3v2.3/v2.4 APIC、FLAC PICTURE、M4A covr，曲库及当前播放优先使用，缺失时回退系统缩略图。Linux 使用自制色块 JPEG 嵌入原合成 MP3/FLAC/M4A，三种提取均与原图逐字节相同。

### C16 已发布 windows-c16-test-20261229-bf4848d
源码 bf4848dd9516f46f4501475b6132fe44a2f090e2，CI 52454537928，转存 52455121785，公开下载 SHA256 5e39495d73180bb578cc669ccad0632c8e0c7cc20f6d88e20265516be40cf0b3。C15 升级、安装启动、卸载、34 项合成歌单宽窄布局、收藏反序与恢复、五个带 ID3 与自制封面的合成 MP3、首行实际封面以及搜索和重载通过。真实私密歌单顺序与授权音质待验。

### C17 沉浸布局与歌词（接续 92ebda6）
参考 youshen2/MeloX #69、2a360d8 的 NowPlayingLyricsPage、MelismaDocument / MelismaLyricsSurface 及 MeloX/Core/Lyrics/TTMLLyricParser.swift。感谢 kmgcc/melismakit-ios 与 kmgcc/melismakit（AGPL-3.0）和 AMLL 的视觉参考。本版没有引入其代码、资源或运行时，独立用 WinUI TextBlock、字符布局矩形、裁剪和 Windows Composition 实现。LyricSweep.cs 保持稳定字重，按实际音节进度推进填色，光晕、长音行抬升和行间错峰，对减少动画与高对比降级。Lyrics/Ttml.cs 支持本地带 begin/end 的 p、直接子 span、agent 对侧对齐、x-bg 伴唱时段、x-translation 与 x-roman，禁用 DTD。不声称全 TTML 或各声部同时独立逐字。Stage.cs 移动音量滑杆、左右扬声器、真实 Windows 设备菜单、歌词/队列切换或居中收起。VolumeSmoke.cs 仅在 GitHub 托管的合成测试进程检查本窗口输入。StageSmoke.cs 使用自写歌词及 Stopwatch 驱动测试时间，RenderTargetBitmap 抓取原生运行视图帧；不能测实际音频时钟、系统合成帧率或证明屏幕最终阴影。Linux 类型检查和 Tests/domain.sh 通过。

### C17 续播和模式（接续 59dcd56）
首次 52455329046 安装版中心偏差检查失败，改用单栏/跨栏真实排版和过渡，以封面中心坐标重新验收。智能随机对照 dev/pre-audio-controls、dev/audio-phase1-2、dev/audio-phase3 三分支同一 blob 808db501143f43578f63c5073e7dffeeb142d0bd 与 Tests/Playback/SmartShuffleChecks.swift 67c56f8a1352bd31e66260355beef484fb66e26d。MeloX/Core/Playback/Queue/{SmartShuffle,PlaybackQueue}.swift、Session/PlayerStore.swift:2068、Networking/NeteaseAPI.swift:555 → Audio/SmartShuffle.cs、App/{QueueOrder,Stage,Playback}.cs。保留当前位置前缀，最近 512 次实际开始、近 12 次、每轮末 12 候选和原打分。无实时 BPM 数据时省略速度项。右键打开策略与坐标选项，DPAPI 记忆，队列按相对位置呈现。∞ 为队尾获取登录后相似歌曲元数据，去重最多 25，测试不请求音源。循环关闭/列表/单曲。智能过渡禁用，仍缺双 deck。Linux 合成回归 1366 位置，300 次近似/跳跃/均衡 280/284/265，服务去重和应用类型检查通过。待 Windows 回归。

### C17 交付 97c714963114546bd0ecfca398134a16afa365ab
Windows 52456000777 安装、升级、启动和卸载通过，1024×768 收起后中心偏差 0.50 DIP，队列滚到底、模式切换、歌词手动保持和反向定位通过。32 帧原生视图采样约 3.895 秒。52456893707 发布 windows-c17-test-20261229-97c7149，公开下载 SHA256 dcb56e8a23eb8e8ee9ac563e7a772cf6021464eb0365f79fcc9c787a3d182d2d。端点数为 0。此提交只从滑杆属性验证联动，VolumeCheck 当时未调用，鼠标和键盘另验。

### C18 规划层检查点（基于 288c9c9，未发布）
Audio/MixPlan.cs 对照 MeloX/Core/Playback/AutoMix，支持拍点候选、短语边界、17 点重叠评分、速度积分与逆映射、EQ 与增益曲线。仅分析输入到计划，不接音频回调，缺实测节拍分析、保调拉伸和双 deck，智能过渡不可启用。Tests/domain.sh 合成 120/61 BPM 得到 32.000/0.000/15.869 秒，低置信回退、取消通过。App/Smoke.cs 接入安装版 VolumeCheck，等待 Windows 日志。

52457109973 安装后首次创建 MediaPlayer 时与预选音量不符。原有播放时 Reset 会重设音量，改为创建即同步，分开验证首次和后续更新。
52457667243 初值和改值通过，测试本身触发纯渲染不可创建音频的断言。保留该断言，音量验证移入 --signal 合成音频阶段。

52458232694 Windows 安装通过，volumeAPI=ok drag=0.350 key=0.360，未确认拖动。C18 让滑轨按实际几何捕获指针，键盘和辅助功能保留 Slider，输入测试用客户区与实际缩放换算屏幕坐标，升级基准为 C17。

### C18 已发布 9a0d16acbecdf7e1f38b21d915ad0ab3f9596e47
Windows 52458935854 C17 升级 C18、安装版交互、卸载通过。volumeAPI=ok drag=0.590 key=0.600，起点 .35，端点数 0。52459629582 非 Latest 预发行 windows-c18-test-20261229-9a0d16a 下载校验 b4836e9e45beab231ca18e4354cee9cd9d4bd806b448737eda58742addaf4810。下一步实机试听、队列拖放、登录后续播与高刷；过渡仅规划层，未接双路播放。

### C19 预研（基于 76d2bf2，未发布）
对照 MeloX/Core/Playback/AutoMix/AutoMixDeckTransitionController.swift 的 cancel、pauseAll 和 finish，在 Audio/OverlapDeck.cs 将两条同格式本地 PCM 经独立 WaveDeck 和原 DSP 图合成同一时间轴。App/WaveSource.cs 同一 MF 生产者处理读和 seek，暂停由 MF 控制；App/Effects.cs → 双路合成音试听与自检 → WaveProbe.cs。只在此入口应用固定交叉淡化。Tests/domain.sh 检查 8 组采样率/声道、非整包进出点、反向定位、取消和混合段分配；安装版 Smoke 走按钮核对 144000 帧。尚未接入普通队列：预读位置不能代替听到的播放时钟。下一步按呈现时钟和队列版本提交唯一一次切换，取消时清 MF 缓冲，补 BeatNet 和保调变速及三段 EQ 后再开放智能开关。无端点不可判断听感。禁止将此检查点作为完整智能过渡发布。

01dfe2c 在 Windows 52460207803 安装版通过真实音效按钮，MF 离线交叉淡化 144000 帧，16 位最大绝对误差 1；AudioRender endpoints=0，未测实际听感。后续 Audio/TransitionClock.cs 按每次过渡创建，暂停/seek 期间不接受完成事件，取消、队列变动或换源失效，过期定位不提交。WaveProbe.Listen 用真实 MediaPlaybackSession 时钟判断进入第二段。Tests/Domain/OverlapChecks.cs 覆盖预读完成但呈现未到、重复提交、取消、两次反向定位及过期事件。未把播放队列绑定到交叉淡化测试，不能视作普通播放已支持 AutoMix。

最终检查点 9de5f96ea10bb21d95e7708d1b4968053cfd1ca4，Windows 52460891110 完整通过（安装、界面按钮、MF 144000 帧误差 1、卸载）。测试包仍为 C18 开发版本标识，未做 C18 → C19 正式升级验收，不发布。无音频端点。复现：MeloXWindows 下 bash Tests/domain.sh，Windows 按 VERIFY_X64.md 操作。

### C19 普通队列检查点（接续 d8850c3）
App/QueuePair.cs 在沉浸队列显示一次性 1s 操作，选择与下一首同为 PCM WAV、各至少 2 秒、同采样率/声道时从头播放。单曲循环不显示。对照 Apple AutoMixDeckTransitionController 交接，采用同一 MF 连续时间轴，Audio/TransitionClock.cs PairTimeline 按实际位置切换曲目及歌词时间，反向定位允许返回前曲。播放中改变相邻关系应停止双曲并保留当前曲内位置。普通点击播放仍单曲，固定交叉淡化不等于节拍匹配。App/QueuePairSmoke.cs 用三首自制 WAV 通过 UIA 调用实际按钮并检查释放。Tests/domain.sh 通过。待 Windows 检查，保留 C18。

1e807d019de0cc6ba8d03110b8f47c0c8556e9da → Windows 52461967676 成功。实际安装版 UIA 队列命令 → MediaPlayer，144000 帧时间轴、生产任务停止释放通过。独立 MF 转码 144000 帧误差 1。日志 no verified device clock; AudioRender endpoints=0。无法证明队列真实出声、实机暂停/跨曲 seek/自然推进 C、编辑竞态。见 VERIFY_X64.md。保持 C18，未发布 C19，不将此次开发包用作升级发行。

### 3e5a263 后的小步回归
QueuePairSmoke.cs 加入截断 WAV 的准备失败、文件锁释放、保留原选择和不启动错误源；有 AudioRender 设备时检查暂停漂移 ≤40 ms、向前/反向 seek、恢复、A→B 不重建源、B→C 只新增一个源。无设备时跳过有声分支，不把安装成功当作自然切歌已验。系统解码失败仅 WaveSource 未送帧且 SourceNotSupported 且非设备错误时允许一次直播放回退，见 Playback.cs MediaFailed；尚未注入真实设备故障。

下一步源码映射（只读 Apple）：
- MeloX/Core/Networking/NeteaseAPI.swift:368–518、911 playbackSource / securePlaybackURL → Windows App/Playback.cs api.Stream。先做仅本机合成流的双源缓冲、Range/超时/过期、换源取消与授权拒绝，不能复用过期 URL 或将 DRM 流交给裸 PCM 解码。
- MeloX/Core/Playback/AutoMix/{BeatNetFeatureExtractor,AutoMixAudioAnalyzer}.swift，后者 391–402、620 起做解码、特征、Core ML 推理与 BeatNetTemporalDecoder。桌面同名目录 MeloXDesktop/Core/Playback/AutoMix。核对 Tools/BeatNet/convert_beatnet.py 与 BeatNet-NOTICE.md 的 CC BY 4.0 权重和代码许可，先验证 Windows CPU 后端、32 秒输入及 50 Hz 激活/拍点/低置信回退，再传给 Audio/MixPlan.cs。
- vendor/AudioStreaming/Sources/AudioStreaming/Streaming/AudioPlayer/AudioPlayer.swift:39、162 AVAudioUnitTimePitch，AutoMixTempoEnvelope.swift 和 AutoMixDeckTransitionController.swift:293–373、459、528。需独立每路保调时间拉伸、延迟补偿、EQ、缓冲和源时间映射；先验证合成正弦恒定音高与拍点对齐。现有 OverlapDeck 拒绝非 1 倍速，不能用直接重采样冒充。

### C19 云端独立分支 dev/windows-c19-cloud（基线 d7426d28dbca236ed9905ccf69451b562e5a71af）
单独工作树。等待 Skydive 的本机结果，禁止据此替换本机成果。未发布、不合并。普通播放不变；沉浸队列一次性 1s 操作从头播放同采样率、同声道、各至少 2 秒的双曲。Audio/PreparedPcm.cs 用原 MF 解码器按 EOF 计数，本地压缩源只保留内存 float 分块，每首最大 128 MiB，WAV 保留原文件读取。Audio/RangeAudio.cs 仅接受已授权的官方 HTTPS PCM WAV、206 和强 ETag，128 KiB 单窗口，6 秒单段超时，拒绝重定向、过期、跨版本拼接，不传 Cookie、不持久化。QueuePair.cs 用现有 api.Stream 验权，拒绝非 WAV 网络地址，25 秒准备超时。取消、换曲、退出中断准备；WaveSource 停止时取消网络读取。普通系统播放仍可播放原支持格式。没有验证网易云实际提供此类 WAV；常见在线压缩源未接双路。没有 BeatNet、变速与自动智能混合。
Tests/domain.sh 回环 WAV 双路对照 240000 帧，前后跳转、暂停读取、拒绝、过期、超时、断流、取消通过。安装自检在队列使用自制 FLAC 和仅绑定 127.0.0.1 的 WAV，另验拒绝和取消。后续以 Windows 日志判断，不以无端点测试代替试听。

1d5e8d2 Windows 52503367038 成功。首次测试揭示 M4A 直接读 EOF 有 97280 帧，原播放时长为 96000 帧。后续准备按实际 EOF 与容器时长较短者裁切，和原单曲渲染逐帧对照。网络条目只记当前音质曾返回 .wav 的提示，不存签名地址，未确定时不展示双曲按钮；选择后重新验权。加入本地 FLAC 与 HTTP Range WAV 组合的 Windows MF 转码逐帧检查。

### 云分支验证完成 dec3044d837ed6db4052c87f44addfe4d5d81336
Windows CI https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52504321428 通过。MP3 90480、M4A 96000、FLAC 96000 帧均与单曲输出一致。FLAC+回环 WAV 经 MF 输出 144000 帧，16 位最大误差 2。安装版队列 UIA 操作、拒绝、取消和释放通过，AudioRender endpoints=0。测试沿用 C17→C18 安装标识，未验 C18→C19。Linux Tests/domain.sh 与 Tests/Services 通过。独立分支未合并或发布，原分支 d7426d2 保持不变。下一步先比较 Skydive 的音源、队列和时钟改动，再按 VERIFY_X64.md 有声复测。远端压缩流仍需可取消的受限解码、保调和节拍对齐，不能把本次固定淡化称为完整 AutoMix。

### 云端续接 dev/windows-skydive-continuation（来自 ac50617，未读取本机改动）
对照 MeloX/Features/Player/Lyrics/AppleMusic/AppleMusicLyricsView.swift:3491–3508、MeloXDesktop/Features/Player/DesktopLyricLineView.swift:131，歌词点击输入是当前曲时间。原 Transport 直接写入合并进度，A 长 6 秒、交叉 1 秒、B 第 2 秒会回到 A 第 2 秒。Audio/TransitionClock.cs PairTimeline.LyricTarget 做反向映射，B 的早期行最早定位到交接时刻，A 越界行保持在交接前。App/Transport.cs 直接按媒体 ticks 定位，避免 Slider 量化，手动拖动仍使用合并时间。Tests/domain.sh 一万次往返；LyricTapSmoke.cs 在托管安装版用自写 TTML 测合成双曲上下文的点击目标，不代表设备出声。仅独立云分支，不合并或发布。

44a9d626336629222117f024b1042ed4cb0bd316 Windows CI 52507616806 成功。托管安装版实际鼠标点自写 TTML 第三行，日志 lyricMap=ok clickB=2->7s；合成双曲上下文，验证请求映射，未证明设备实际定位。AudioRender endpoints=0。歌词 CompositionTarget.Rendering + Stopwatch，进度条 50 ms 刷新；模拟 60/120/144/165/240 Hz 步进通过，未验真机高刷。已按要求暂停云端，未接管本机、未检查 Skydive 本地成果，未发布。待本机连接后先只读检查工作树、音频端点和显示刷新率，再按 VERIFY_X64.md 实测。窗口及封面真机对照待做。

### 云端第一阶段（7bd9db6 后，隔离分支）
PlayerStore.swift:547、590、2068 → Catalog.cs、CollectionView.cs、HomeSections.cs、QueueOrder.cs。单击收藏/歌单按当前过滤及排序补齐分页，完成前不替换队列；维持所选及随机顺序，搜索单曲复用或追加。SideQueue.cs 与 Stage.cs 复用 BuildQueueRow 及虚拟化，区分当前、历史和待播。自动续播检查与 Similar 相同的官网会话范围，账号采用/清空后重置提示，未获得播放权限的歌曲仍交由 api.Stream 拒绝。QueueContextSmoke.cs 在安装版执行按钮和模拟账号流程，明确拦截合成条目的外部音频请求，真实媒体路径仍由本地信号单独回归。待 Windows。

第一阶段 44b2a61，Windows 52551163517 通过安装、UIA 真实行点击、1366 条跨页/上一首下一首/播放全部/随机/搜索去重/乱序及失败、相似续播账号恢复与失效、卸载。模拟歌曲仅验证选择和上下文，MF 混合使用原合成音频验证。截图 1028×760、824×612，scale=1，未证明 150% 或高刷。检查发现打开侧栏时第 105 首不在可视范围，补当前项定位并保留手动滚动。备用本地成果未同步。

### 阶段二起点 · 随机偏好
对照 feature/smart-shuffle 8b75caf0 的 MeloX/Features/Player/NowPlaying/ShufflePreferencesSheet.swift 及 SmartShuffle.swift。Stage 随机键单击开关，长按、右键或系统上下文键打开。自定义平面从左至右少听到常听，从上至下跳跃到相似，方向键 5%。应用才提交至 QueueOrder 既有偏好、历史和持久化。Smoke.CheckLongLyrics 由实际模式键打开上下文弹层，UIA 选自定义、共用坐标处理、UIA 应用并检查前缀与后续集合。物理长按和键盘、实际高刷仍需真机。未发布。

76ee4c4 + 1957e68，Windows CI 52553106889 全通过（含安装、覆盖升级、运行、卸载）。Windows-native-views 18156904939 的 sidebar-queue.png 可见 101–109，105 在中间高亮；sidebar-small.png 824×612；sidebar-art.png 自制嵌入封面；shuffle-pad.png 75%/25%。检查 1366 虚拟化末尾、上下文保留、应用偏好后前缀与后续集合。弹层通过实际按钮的 ContextFlyout.ShowAt 打开，未注入长按、右键或物理拖动。模拟登录，不含真实账号数据；FLAC + 本机 HTTP Range WAV 进入 MediaPlayer，AudioRender endpoints=0，未验声音、设备时钟、150% 或高刷。保留本机补丁与 waveStarts 复查，未发布。下一批：授权音质切换与失败回滚、独立桌面歌词，再处理设置和迷你播放器等。

### dev/windows-dj · 从 ac23222 分叉，未发布
98589e0 及后续：侧栏 DJ 模式 → 开启自动 DJ → 点本地队列起始曲。App/DjDesk.cs 双 Deck + 实际交叠区 PCM 峰值及实测拍线，返回队列保留开关，本次进程有效。App/DjMode.cs 复用 QueuePair、WaveDeck.PrepareLocal、OverlapDeck、PairTimeline。每两首一组，组间普通播放。Audio/DjGrid.cs 对首尾最多 24 秒检测瞬态并拟合 65–185 BPM，分数是网格覆盖而非概率。缓存 96 条路径、长度、修改时间及方向，20 秒超时。等速或半双倍关系下预计漂移不超过 20 ms 才对齐，末段约四拍；其余同格式回退 1 秒，解码失败、不同采样率/声道、单曲循环、线上曲目走普通路径。没有保调变速、调性、强拍/小节识别、跨组无缝接歌或手动推子。未动本机补丁和 C18。原有音质切换、桌面歌词、设置及迷你播放器待办保留。
验证：MeloXWindows 下 bash Tests/domain.sh 或 Windows ./Tests/domain.ps1；安装版 --smoke 的 CheckDj 使用合成 WAV 点击侧栏、开关、真实队列行，检查送入 MediaPlayer 的合成源和回退。真机需实听 A/B 相位、暂停、拖过交接再反向定位、切歌和停用，测 150% 与高刷。

d844b81 · Windows 52558638875 安装回归通过，实测合成 120→120 BPM 混合 2.40 秒、B 从 0.280 秒开始，120→150 BPM 回退。AudioRender endpoints=0。随后按用户新增要求改全窗口 DJ 台：App/DjVinyl.cs 双唱盘以媒体位置驱动，Esc/返回只退出显示；App/LocalMusic.cs 开启 DJ 后从筛选和排序结果构建上下文，关闭后维持原有追加方式。新增安装版过滤本地曲库、分析时取消、重新点击、大小窗布局和返回断言。
全窗口工作台中心同步切换实际圆角方封面，左右唱盘标签同源，普通状态栏及导航隐藏。WAV 的 RIFF id3/APIC 封面限长读取；安装测试把自制图写入合成 WAV 并检查中心解码图与选中项。无端点仅证明向播放器提交合成源及 UI/数据状态，不能证明转速、听感或物理屏幕刷新率。

c0632c9 Windows CI 52560254922 通过。截图 18160703043，1028×760 与 824×612，均 scale=1，现场显示 0xC00D36FA（AudioRender endpoints=0）。勿把提交音源、切换 UI 或离线混音当作设备出声。切歌增量：DjSleeve.cs 采用两路对称增益交点切换中心封面和标题，Composition 位移/透明度 335ms，上一帧方向跟随反向跨界，减少动态直接替换；保留 PairTimeline 音频和歌词时钟。Smoke 额外注入合成时间点和快速连续切换，非硬件计时。

1b3c345 Windows 52561552610：安装版已跑完 sleeve-midpoint/skip/reduced 并写出 smoke.ok，但退出发生 WinUI 参数错误（0xc000027b），不能标为通过。去掉动画批次完成事件/后续 DispatcherQueue，改用已有渲染帧回收旧层，退出工作台主动清理封面，保留原退出与安装断言。原始日志无完整堆栈，不宣称已确诊。

83388a8 Windows 52562625935 全通过（含退出、卸载、sleeve-midpoint/skip/reduced）。保留普通退出路径，未规避退出码。最后按反馈使用纯深炭底与微透中性层、灰阶唱片，红紫只作识别色。独立保调试验见 dj-stretch-probe/；HOW 2 DJ 及收藏/推荐双来源待办见 DJ_RECOMMENDATIONS.md。均未接入发布版。

### DJ 本轮暂停 · dev/windows-dj
功能冻结 564854e479ab7a0717e0225684259a83e074209d，Windows https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52563594545 全通过，Windows-native-views 18161393704 的 dj-aligned.png、dj-fallback.png 已查看。1028×760、824×612 实际安装版，合成 WAV，深炭灰双黑胶、中央封面及标题，覆盖本地选曲、取消、恢复准备、装载、回退、切换动效状态、音量和返回。AudioRender endpoints=0，图中红字 0xC00D36FA 是真实无端点；未证实听感、硬件时钟、持续轮转、真机高刷与 150%。未发版或合并。等用户后续指令再继续，唯一视觉方向为纯黑双黑胶中央封面与两种推荐来源；两种推荐仍是计划，详见 DJ_RECOMMENDATIONS.md。保留 C18 及本机独立改动。
