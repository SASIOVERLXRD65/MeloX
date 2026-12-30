# Sonora 的 iPhone 与 iPad DJ 验收记录

开发分支为 `dev/ios-dj`，从 `dev/audio-quick-effects` 的 `04765530bd854acf46c4c115a9296b0aa524df39` 分出。本轮基线为 `ba9ea594c2173e4f0aa7bd2cd7172e365a1ccc4c`。代码与自动检查截至 `0391d45497e96655d0a7b2d7982bd2e134eb00ee`。构建时以 `reports/revision.txt` 中的完整提交为准。

Sonora 是内部研发名。iOS 版本仍为 2.0，构建号 9110601。主应用标识为 `Lxrd.Sonora`，Widget 为 `Lxrd.Sonora.LyricsWidget`，Watch 为 `Lxrd.Sonora.watchkitapp`。工程、方案和内部文件名仍使用 MeloX。独立安装不迁移旧应用数据，未设置第三方签名团队或旧 App Group。本轮没有合并、Tag、公开发行或 Windows 变更。

## 从主导航使用

1. iPhone 在底栏点唱盘「DJ 模式」。iPad 在原生侧栏选同一项。初装默认保留首页、发现、DJ、资料库和搜索五项，云盘在资料库。已有自定义顺序和独立云盘设置继续有效，较多项目沿用系统的溢出导航。
2. 可以从空播放器开始。「本地音乐」可导入有权使用的音频。来源菜单也可选普通队列、登录后的「我的喜欢」和已启用的下载。点选歌曲装入 A，再指定 B 或由自动模式从当前来源继续选。手动模式允许 B 留空，明确指定的 B 无法解码时会报错，不会替换成其他歌曲。点「开始混音」才准备音频。当前播放快捷键和播放页「··· → DJ 模式」可直接接入普通播放器进度。
3. 切换标签、展开或收起全屏都保留会话。可以点底部正在混音的曲目返回。手机手动模式下，两个播放键和交叉推子固定在队列上方。iPad 全屏横向可并列操作双盘。关闭工作台的 × 明确结束混音并返回，选曲页左上角可回上个标签。准备时可取消。
4. 主入口为 `ContentView` 的 `AppTab.dj`。`MeloXApp` 持有唯一 `DJWorkspace`，其 `begin(_:)` 只在没有现存会话时新建输出。`DJAudioEvents` 在切到其他标签后仍处理耳机拔出和系统中断。`DJStartPage.swift` 的选曲不会写入普通队列。每个标签保留原来的导航路径。

## 先验收真实入口

上一轮 [M2 运行记录](https://codemagic.io/app/6b31d0f7d35a7279505f3fd9/build/6b346219f9d6b701b71aae6c) 对应 `ba9ea59`。构建测试目标成功。iPhone Duo 在 147.95 秒后失败，最后可见的状态为「A · 正在读取波形」。这个旧状态覆盖打开文件、解码、指纹和波形，无法从它断言根因。iPad Pro 13-inch (M5) 在准备测试时出现 `XCTWaiter(StallHandling) handleStalledWait:`，未确认进入 DJ。本轮 Linux 没有验证上述两台设备的问题已消失。更早期的 [运行记录](https://codemagic.io/app/6b31d0f7d35a7279505f3fd9/build/6b342851f9d6b701b71a9225) 仅有退出码 65，不能据此判定调试器或位数警告是原因。

1. 手动选择 `dev/ios-dj` 的目标提交，运行 Codemagic **Sonora DJ - Main tab and Now Playing on iPhone and iPad Pro**（`ios-dj-ui`）。Mac mini M2、Xcode 27.2，预检核对分支、SHA 和工具链。按 iOS 27 库存优先选 iPhone 18 Pro Max、iPad Pro 13-inch (M5)，缺少时选其他常规大屏和 iPad Pro。排除 Duo。实际机型、系统和 UDID 以 `reports/dj-devices.json` 为准。
2. 两台共用一次 `build-for-testing`。编译后逐一比对应用内四段 WAV 的 SHA256。分设备等候 `simctl bootstatus`，每台仅执行一次 `test-without-building`，验证两个独立用例。没有付费、重置设备或失败重跑步骤。
   - `testDJFromMainTab()` 从空普通队列点底栏或侧栏，清空选曲、手选 A/B、准备、暂停、切换标签和全屏、旋转、单独启动 B 和停 B、离开标签观察时钟，再切自动、退出和重入。仅在实际出现可点击的取消窗口时点取消，缓存直达会记录 `no-cancellable-window`。取消和超时另有可控的独立回归。
   - `testDJFromNowPlaying()` 保留原队列、收藏与更多按钮位置、音效入口、36 秒时长、时钟、暂停、手动模式、旋转、双盘、恢复、A 轨启停、队列和退出断言。两条路径的准备等待上限仍为 90 秒。
3. 查 `reports/dj-ui.log`、`dj-{iphone,ipad}-boot.log`、`*-classification.txt`、`*-exit.txt`、`*-xcodebuild.log`。每台保留 summary、tests、两份 test-details 和 activities、附件清单、可用截图以及失败时的原始 xcresult 压缩包。预启动失败只记 boot-exit，不伪造 xcodebuild 状态。运行器栈与 DJ 活动证据分开判断，缺失结果、设备不符或跳过用例均不通过。首台失败仍会跑第二台。
4. 只有模拟器 Debug 合成测试会记录 `Library/Caches/SonoraDJ-steps.log`。运行结束后尽量导出为 `dj-{iphone,ipad}-stages.log`，按单调时钟和准备以来秒数定位权限、缓存、格式、真实帧数、解码、波形、首尾节拍、证据类型和输出。无音频、URL、账号或歌名。应用未启动或容器不可读时可能无记录。临时工程和 scheme 由脚本在退出时还原。
5. 两台的两条入口通过后，在**同一 SHA** 手动运行 **Sonora DJ - Apple validation + unsigned Watch test IPA**（`ios-dj-watch-ipa`）。已包含 `ios-dj` 的编译、信号和回归，无须另跑。两种包校验 ZIP、依赖、未签名状态、主程序一致性、标识、模型、入口标记、源提交、无测试资源及 SHA256。交付目录只保留 `verified/Sonora-DJ-Watch-unsigned.ipa` 及同名 `.sha256`。两流程独立，需核对 `reports/revision.txt`。未签名包需合法签名试装。

## 播放路径与限制

- `MeloX/Features/Player/NowPlaying/NowPlayingSongActions.swift` 使用 `now-playing-dj-console` 入口。`NowPlayingView.swift` 持有全屏展示状态，旋转不重建播放会话。播客和一起听不开放此入口。
- `MeloX/Features/Player/DJ/DJSession.swift` 的 `prepare(_:)` 异步准备 A、B 两轨，状态文字来自权限检查、完整音频准备、解码、节拍分析和输出启动。深色玻璃提示可取消，遵循减少动态效果设置。普通播放器在准备期间继续运行。DJ 输出成功启动后才按原进度接管。退出时只恢复原本播放且未被切歌、拖动或外部接管的会话。发生中断或设备拔出需要显式继续。
- `DJLoader.swift` 使用原有本地媒体、用户音源、下载和权限校验。在线路径只接受授权完整音源和 HTTPS，下载文件上限 128 MiB，临时文件在加载结束后清理。拒绝试听或不完整内容，不尝试普通播放器的外链兜底。原生 44.1 kHz 双声道 16 位 PCM WAV 由 `DJWaveFile` 校验 RIFF 块和帧数后分块读取。其他支持格式由 AVAssetReader 解码为同一格式，每轨限 3 至 600 秒。十分钟约 101 MiB，换轨时还可能有新旧缓冲短暂共存。
- `DJWork.swift` 将同步读取放到独立队列，最多两个并发工作项。解析权限上限 30 秒，单轨解析后本地处理 36 秒、在线处理 120 秒，单个 BeatNet 窗口 10 秒，相似推荐 12 秒，完整收藏 45 秒。超时会结束本次等待，取消读者并忽略迟到结果。系统底层 I/O 若不响应取消，可能仍短时占用工作线程。A 或指定 B 失败保留普通播放，自动 B 可降级为单轨。每次填充最多四个候选，未对所有候选合计承诺固定总时长。
- `DJLocalCache.swift` 仅重用当前仍可读取的本地文件，校验来源、曲目、文件号、长度、修改时间和已登记的 PCM 指纹。最多两项和 64 MiB，收到内存警告会清理。活跃轨道保有独立引用。分析记录按曲目 ID 与 PCM SHA256 区分，`sonora.dj.grids.v1` 最多 256 条记录和 512 个交接历史。手动首拍、BPM、CUE 和 8 个记忆点跟随对应录音。
- `MeloX/Core/Playback/AutoMix/AutoMixAudioAnalyzer.swift` 的 `djWindow(samples:regionStart:)` 复用已有 BeatNet 特征提取及推理。已解码 PCM 用 31 抽头半带滤波、双声道平均和二倍抽取生成 22.05 kHz 单声道窗口，无需重开文件。模型超时或缺失仍按实测瞬态判定，无法建立节拍时顺接。设备上的 Core ML 结果由 `DJGrid.measure` 与 5 ms 波形瞬态交叉检查。分开处理首尾各 32 秒，短曲只测一次。自动对拍要求拟合度至少 0.72 且有小节首拍，校验倍速、半速与 ±8% 变速边界。按四拍小节尝试 4、2、1 小节交接。置信度、拍号、速度、时长或余量不适合时按曲终顺接。未知调性和节奏不填默认值。可手动校正，不能保证处理自由速度或变拍录音。
- `DJCatalog.swift` 以实际网格、已有调性及曲风元数据、历史衔接评分。未分析项稳定排序。未登录或本地曲目从普通未播队列匹配，在线相似推荐只使用可用的服务歌曲 ID。「我的喜欢」通过 `LibraryStore.favoriteSongsForPlayback()` 读取完整分页，按 ID 去重，排除已播、当前、不可用和已装入的歌曲。每次自动加载至多尝试四个候选，避免批量下载整个库，可取消后继续选曲。
- 切换来源时取消旧请求。尚未播放且不在新来源的待播轨由渲染线程检查交接代数和播放状态后撤出。主线程等回执再装入新轨，不把撤掉的歌曲记成已听。正在交接的两轨自然完成，手动状态下保留双轨，回自动时重新校验。收藏加载失败或空集合不会偷偷接回推荐。
- `DJOutput.swift` 的 AVAudioSourceNode 连接 `vendor/AudioStreaming/Sources/AudioStreaming/DJ/DJMixer.swift` 和 `vendor/AudioStreaming/Sources/MeloDJ/MeloDJ.cpp`。一个主线程控制写入者，一个音频渲染读取者，256 个有界命令槽和三缓冲快照。连续控制最多占用 240 个槽，给双盘松手和传输指令留出余量。完全饱和时由会话在下一次轮询补交松手。PCM 在控制侧释放。回调不访问网络、文件、模型或用户偏好。两路共享采样时钟，通道增益、三段 EQ、滤波和推子平滑处理，再等功率交叉混音和双声道联动峰值保护。该保护针对采样峰值，不能保证重建后的真峰值。
- `DJControls.swift` 和 `DJStage.swift` 以输出时钟驱动双波形、拍格、提示点、当前循环、唱盘、主导曲封面及电平。两条波形各覆盖相同的 10 秒输出时间。手动拖盘按角位移正逆读取实际 PCM，松手回到目标位置。SYNC 在音频块边界匹配相位。支持 4、8、16 拍循环，长按可更改 CUE 或清除记忆点。教程随播放、搓盘、记忆点和交叉推子操作推进。窄屏切换 A/B，宽屏并排显示。

## 上游与授权

- 保留 MeloX 的 [GPLv3](../../LICENSE) 与原有版权。PV Tool 相关内容继续单独遵守[非商业许可](../../MeloX/Resources/PVTool-LICENSE.txt)。[BeatNet 声明](../../MeloX/Resources/Models/BeatNet/BeatNet-NOTICE.md) 记录 Mojtaba Heydari、CC BY 4.0 及既有 Core ML 转换。
- 使用 [Signalsmith Stretch](https://github.com/Signalsmith-Audio/signalsmith-stretch/tree/a670068d9aeb64913331d5cc29337b19a457a7df) 和 [Linear](https://github.com/Signalsmith-Audio/linear/tree/7bb1c8f36794d6980080ce817c91f8da8fe56a66) 的 MIT 头文件，保留[两份许可](../../MeloX/Resources/Signalsmith-LICENSE.txt)。Stretch 上游 1.4.0 的头文件内部版本为 1.3.2，以提交为准。双声道窗口 2048、步长 512，实测配置的输入和输出延迟各 1024 帧。按速率预读 1966 至 2129 帧补偿，尾界补零，循环预读绕回。连续变速和保调循环跨界尽量保留频谱历史。修改未进入预读区的循环边界不再重新预热。
- 匹配因素参考阿伟（weijun8421）的 [HOW 2 DJ](https://github.com/weijun8421/how2dj/blob/5a8b7d0/macos/Sources/HOW2DJCore/Harmony.swift)，附 [MIT 许可](HOW2DJ-MIT.txt)。指定的 `1389045` 下没有该 Swift 文件，实际核对 `5a8b7d0` 的 macOS 源码。算法独立实现，不依赖外部搭配数据库或 Supabase。
- 核对 Mixxx 2.5.0 的 [许可](https://github.com/mixxxdj/mixxx/blob/2.5.0/LICENSE)、[倍半速同步](https://github.com/mixxxdj/mixxx/blob/2.5.0/src/engine/sync/synccontrol.cpp) 和[量化循环边界](https://github.com/mixxxdj/mixxx/blob/2.5.0/src/engine/controls/loopingcontrol.cpp)。仅参考行为，无 Mixxx 源文件、资源或依赖引入。

## 可复现的本轮信号检查

在仓库根目录执行。只用程序自制的脉冲与测试音。可在 Apple 主机另行执行最后一行，Linux 不具备对应 SDK。

```bash
bash Tests/DJ/run.sh /tmp/Sonora-DJ-signals.zip
bash Tests/Audio/run.sh
python3 -m unittest -v Tools.Tests.test_dj_diagnostics Tools.Tests.test_dj_ui_fixture \
  Tools.Tests.test_quick_effects Tools.Tests.test_playback_song_switch Tools.Tests.test_pre_audio \
  Tools.Tests.test_smart_shuffle.SmartShuffleTests.test_shuffle Tools.Tests.test_sonora_identity \
  Tools.Tests.test_sonora_packaging Tools.Tests.test_desktop_artist_catalog Tools.Tests.test_desktop_playlist_queue
bash .github/scripts/check_quick_effects_ui.sh testDJFromMainTab
```

Linux x86_64，Swift 6.2.4，Clang 17，C++17，优化构建。25 项便携回归通过，包含设备筛选、模拟命令故障、工程注入、导航外的原播放功能和测试包拒收检查。原音效信号、分析、缓存、取消及回退通过。Apple UI、Core ML 运行时和实际音频设备均未在该主机执行。

- 真实导航数据结构通过初装、自定义顺序、旧版独立云盘、固定页去重和重置。`DJWorkspace` 从空播放器手动装载双轨，通过切换入口共用输出、A/B 分别计时、主导轨切换、取消、指定 B 失败和原队列恢复检查。合成 WAV 通过实际读取队列、节拍检测、会话自动补曲与渲染器，完成两次对拍和一次无拍顺接。该检查允许异步补曲后再推进离线时钟，无法证明真实设备上不会断流。
- 0.92× 与 1.08× 播放 55、82、247、523 Hz 混合信号，按 250 ms Hann 窗口分别测量八段。四个分量变化绝对值最大 0.96 dB。试验中的 1,024 帧变速窗口使低频相邻分量衰减超过 30 dB，未采用。编辑尚未进入预读区的循环边界，渲染样本与不编辑的对照逐帧相同。单一合成频组不能代表所有录音的保真度。
- 同一份 WAV 压缩包 SHA256 为 `ebdab170fae0b373c0f2256dae3c1307cd409777b13fbb2826f52e92c42fd2be`。三首脉冲曲分别为 120、125、118 BPM，各 36 秒，末尾 8 秒无节拍参考音应顺接。测试包含三曲两次真实 PCM 交接、无节拍回退、首拍和倍半速、切换来源、空收藏、异步取消、4/8/16 拍、双向搓盘、教程、推子、频率响应、内存回收和普通播放恢复。会话检查替换了 Apple I/O 与服务，使用真实 DJSession、Swift 桥和 C++ 渲染器。
- +8% 保调的 880 Hz 信号测得 880 Hz。±8% 的非整帧循环连续超过 12 圈，音高、边界能量和位置检查通过。左右分离脉冲每组对比 13 个拍点，120 对 112、125、129 BPM 的最大起音偏差分别为 0.272、0.317、2.426 ms。
- `Tests/DJ/ControlRace.cpp` 并发发送 32,768 条控制命令，4,096 个释放请求全部确认。普通、AddressSanitizer 加 UndefinedBehaviorSanitizer 和 ThreadSanitizer 构建通过。用 GCC 14.2 分别加 `-O1 -pthread -fsanitize=address,undefined -fno-omit-frame-pointer` 和 `-O1 -pthread -fsanitize=thread` 编译该文件与 `MeloDJ.cpp`，包含目录为 `vendor/AudioStreaming/Sources/MeloDJ/include`。压力测试的内存和未定义行为检查也通过。检查器运行时间不纳入性能表。

最后一次完整运行的回调计时如下。每档 2,000 块，44.1 kHz，未观察到渲染循环中的 C++ operator new 调用。虚拟机上按帧长计算超时，不等于测得硬件爆音。

| 帧数与负载 | 单块预算 | P99 | 最大耗时 | 超时块数 |
| --- | ---: | ---: | ---: | ---: |
| 512 双轨保调 | 11.610 ms | 1.484 ms | 3.361 ms | 0 |
| 256 双轨保调、搓盘与双通道调节 | 5.805 ms | 1.417 ms | 4.126 ms | 0 |
| 128 同上 | 2.902 ms | 0.614 ms | 2.174 ms | 0 |

前一轮基线最后一次为 0/0/7。本轮同一渲染代码上一次完整运行为 0/4/1，256 帧最长 8.108 ms，128 帧最长 3.771 ms。小缓冲尚未稳定验收。调试时优先用 Instruments 的 Audio System Trace 对照实际路由帧数和变速重新定位开销，不以平均耗时替代最坏情况。

## 下一轮真机检查

先调低音量，将压缩包解压。在主导航「DJ 模式 → 本地音乐 → 导入音频」选四段 WAV，先选 01、02 作为 A、B，再点「自动 DJ → 开始混音」。另从普通播放页的三点菜单检查接入与返回。仅使用自制测试信号或明确有权使用的本地媒体。

- 比较冷启动、缓存命中和取消准备，检查前台、后台、耳机拔出、蓝牙切换、来电和退出后普通队列、进度、收藏、歌词及原音效状态。
- 观察两次自动交接、无拍曲顺接、当前封面和标题切换、暂停冻结。分别记录自动识别与手动校正结果。确认切换来源时已响起的轨道不被切断，待播列表排除旧推荐。真实账户的全量收藏、在线权限和推荐仍需用户授权环境验证。
- 在 iPad 横屏同时拖两盘和推子，在 iPhone 双方向检查滚动、切换轨道、8 个记忆点、教程和减少动态效果。长时间双轨变速、频繁切换及低内存场景需实测。未验证 AirPlay、蓝牙端到端延迟、Watch 遥控以及真机签名安装。
