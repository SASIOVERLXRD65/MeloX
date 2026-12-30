# Sonora 的 iPhone 与 iPad DJ 验收记录

开发分支为 `dev/ios-dj`，从 `dev/audio-quick-effects` 的 `04765530bd854acf46c4c115a9296b0aa524df39` 分出。本轮基线为 `b09afefdb5e05dc3581430eec2a03ea053fa19f8`。本轮代码及测试截至 `6be5c04257a6239632c0647111e79a2572bb15ad`。构建时以 `reports/revision.txt` 中的完整提交为准。

Sonora 是内部研发名。iOS 版本仍为 2.0，构建号 9110601。主应用标识为 `Lxrd.Sonora`，Widget 为 `Lxrd.Sonora.LyricsWidget`，Watch 为 `Lxrd.Sonora.watchkitapp`。工程、方案和内部文件名仍使用 MeloX。独立安装不迁移旧应用数据，未设置第三方签名团队或旧 App Group。本轮没有合并、Tag、公开发行或 Windows 变更。

## 先验收真实入口

1. 在 Codemagic 手动选择 `dev/ios-dj` 的目标提交，运行 **Sonora DJ - Now Playing on iPhone and iPad**（`ios-dj-ui`）。使用 Mac mini M2 和 Xcode 27.2。预检会核对分支、SHA、工作区和工具链。此流程不打包。两台模拟器共用一次编译，各自只执行一次 `MeloXTabletUITests.testDJFromNowPlaying()`。
2. 打开播放页的队列，确认收藏在更多按钮左侧、原音效入口仍在。依次检查「··· → DJ 模式」、36 秒测试源、真实输出时钟前进、总暂停、手动模式、旋转保持暂停、宽屏双盘位置、恢复、单独暂停及重启 A 轨、折叠队列和退出返回。检查截图是否有遮挡。测试中不会自动登录或请求歌曲。
3. 若失败，先看 `reports/dj-ui.log` 和相应的 `dj-{build,iphone,ipad}-exit.txt`、`*-xcodebuild.log`。若生成了测试结果包，查看 `*-summary.json`、`*-tests.json`、`*-test-details.json`、`*-activities.json`、附件清单、截图和失败时的 `*-xcresult.zip`。用 Xcode 打开解压后的结果包。首台测试失败仍会运行第二台。脚本传播第一个失败的 xcodebuild 状态，缺失结果、跑错设备或跳过测试也不能通过。编译失败时没有可运行的测试。结果包或附件本身缺失时无法补出截图。
4. 两台入口验证通过后，在**同一 SHA** 手动运行 **Sonora DJ - Apple validation + unsigned Watch test IPA**（`ios-dj-watch-ipa`）。它已经包含 `ios-dj` 的编译、信号和回归检查，无须单独再跑一遍。两个包均校验 ZIP、二进制依赖、未签名状态、主程序一致性、标识、资源、源提交及 SHA256。交付目录只保留 `verified/Sonora-DJ-Watch-unsigned.ipa` 及同名 `.sha256`。UI 和打包流程独立，需人工核对两者的验证记录对应同一提交。未签名包需用户自行合法签名。

前一版 [M2 模拟器记录](https://codemagic.io/app/6b31d0f7d35a7279505f3fd9/build/6b342851f9d6b701b71a9225) 中两台均返回 65，留下的日志不足以定位失败断言。不能据此将 `invalidDigitCount(91016)` 或 debugger version lookup 警告认定为原因。旧测试队列标为 214 秒且从 36 秒开始，DJ 另行生成 58 秒 CAF。本轮统一用与导入测试相同的 WAV，临时将资源注入 Debug 模拟器的应用目标。编译后逐个核对字节 SHA256，走真实 DJLoader、AVAssetReader、节拍分析和输出路径。退出时恢复原工程与 scheme。设备包检查拒绝这些 WAV、合成信号压缩包和测试组件。本轮尚无 Apple 编译、模拟器或真机结果。

## 播放路径与限制

- `MeloX/Features/Player/NowPlaying/NowPlayingSongActions.swift` 使用 `now-playing-dj-console` 入口。`NowPlayingView.swift` 持有全屏展示状态，旋转不重建播放会话。播客和一起听不开放此入口。
- `MeloX/Features/Player/DJ/DJSession.swift` 的 `prepare()` 异步准备 A、B 两轨，状态文字来自权限检查、完整音频准备、解码、节拍分析和输出启动。深色玻璃提示可取消，遵循减少动态效果设置。普通播放器在准备期间继续运行。DJ 输出成功启动后才按原进度接管。退出时只恢复原本播放且未被切歌、拖动或外部接管的会话。发生中断或设备拔出需要显式继续。
- `DJLoader.swift` 使用原有本地媒体、用户音源、下载和权限校验。在线路径只接受授权完整音源和 HTTPS，下载文件上限 128 MiB，临时文件在加载结束后清理。拒绝试听或不完整内容，不尝试普通播放器的外链兜底。AVAssetReader 解码为 44.1 kHz、双声道、有符号 16 位 PCM，每轨限 3 至 600 秒。十分钟约 101 MiB，换轨时还可能有新旧缓冲短暂共存。
- `DJLocalCache.swift` 仅重用当前仍可读取的本地文件，校验来源、曲目、文件号、长度、修改时间和已登记的 PCM 指纹。最多两项和 64 MiB，收到内存警告会清理。活跃轨道保有独立引用。分析记录按曲目 ID 与 PCM SHA256 区分，`sonora.dj.grids.v1` 最多 256 条记录和 512 个交接历史。手动首拍、BPM、CUE 和 8 个记忆点跟随对应录音。
- `MeloX/Core/Playback/AutoMix/AutoMixAudioAnalyzer.swift` 的 `djWindow(_:tail:)` 复用已有 BeatNet 特征提取及解码。设备上的 Core ML 结果由 `DJGrid.measure` 与 5 ms 波形瞬态交叉检查。分开处理首尾各 32 秒，短曲只测一次。自动对拍要求拟合度至少 0.72 且有小节首拍，校验倍速、半速与 ±8% 变速边界。按四拍小节尝试 4、2、1 小节交接。置信度、拍号、速度、时长或余量不适合时按曲终顺接。未知调性和节奏不填默认值。可手动校正，不能保证处理自由速度或变拍录音。
- `DJCatalog.swift` 以实际网格、已有调性及曲风元数据、历史衔接评分。未分析项稳定排序。未登录或本地曲目从普通未播队列匹配，在线相似推荐只使用可用的服务歌曲 ID。「我的喜欢」通过 `LibraryStore.favoriteSongsForPlayback()` 读取完整分页，按 ID 去重，排除已播、当前、不可用和已装入的歌曲。每次自动加载至多尝试四个候选，避免批量下载整个库，可取消后继续选曲。
- 切换来源时取消旧请求。尚未播放且不在新来源的待播轨由渲染线程检查交接代数和播放状态后撤出。主线程等回执再装入新轨，不把撤掉的歌曲记成已听。正在交接的两轨自然完成，手动状态下保留双轨，回自动时重新校验。收藏加载失败或空集合不会偷偷接回推荐。
- `DJOutput.swift` 的 AVAudioSourceNode 连接 `vendor/AudioStreaming/Sources/AudioStreaming/DJ/DJMixer.swift` 和 `vendor/AudioStreaming/Sources/MeloDJ/MeloDJ.cpp`。一个主线程控制写入者，一个音频渲染读取者，256 个有界命令槽和三缓冲快照。PCM 在控制侧释放。回调不访问网络、文件、模型或用户偏好。两路共享采样时钟，通道增益、三段 EQ、滤波和推子平滑处理，再等功率交叉混音和双声道联动峰值保护。该保护针对采样峰值，不能保证重建后的真峰值。
- `DJControls.swift` 和 `DJStage.swift` 以输出时钟驱动双波形、拍格、提示点、当前循环、唱盘、主导曲封面及电平。两条波形各覆盖相同的 10 秒输出时间。手动拖盘按角位移正逆读取实际 PCM，松手回到目标位置。SYNC 在音频块边界匹配相位。支持 4、8、16 拍循环，长按可更改 CUE 或清除记忆点。教程随播放、搓盘、记忆点和交叉推子操作推进。窄屏切换 A/B，宽屏并排显示。

## 上游与授权

- 保留 MeloX 的 [GPLv3](../../LICENSE) 与原有版权。PV Tool 相关内容继续单独遵守[非商业许可](../../MeloX/Resources/PVTool-LICENSE.txt)。[BeatNet 声明](../../MeloX/Resources/Models/BeatNet/BeatNet-NOTICE.md) 记录 Mojtaba Heydari、CC BY 4.0 及既有 Core ML 转换。
- 使用 [Signalsmith Stretch](https://github.com/Signalsmith-Audio/signalsmith-stretch/tree/a670068d9aeb64913331d5cc29337b19a457a7df) 和 [Linear](https://github.com/Signalsmith-Audio/linear/tree/7bb1c8f36794d6980080ce817c91f8da8fe56a66) 的 MIT 头文件，保留[两份许可](../../MeloX/Resources/Signalsmith-LICENSE.txt)。Stretch 上游 1.4.0 的头文件内部版本为 1.3.2，以提交为准。双声道窗口 2048、步长 512，实测配置的输入和输出延迟各 1024 帧。按速率预读 1966 至 2129 帧补偿，尾界补零，循环预读绕回。连续变速和保调循环跨界尽量保留频谱历史。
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
bash .github/scripts/check_quick_effects_ui.sh testDJFromNowPlaying
```

Linux x86_64，Swift 6.2.4，Clang 17，C++17，优化构建。21 项便携回归通过，包含模拟命令失败的诊断测试。另用 Swift 直接验证 iOS、macOS 的歌词时钟、刷新和行位置逻辑，临时移除 SwiftUI 环境键，桌面歌词同步通过。原音效信号、分析、缓存、取消及回退通过。Apple UI、Core ML 运行时和实际音频设备均未在该主机执行。

- 同一份 WAV 压缩包 SHA256 为 `ebdab170fae0b373c0f2256dae3c1307cd409777b13fbb2826f52e92c42fd2be`。三首脉冲曲分别为 120、125、118 BPM，各 36 秒，末尾 8 秒无节拍参考音应顺接。测试包含三曲两次真实 PCM 交接、无节拍回退、首拍和倍半速、切换来源、空收藏、异步取消、4/8/16 拍、双向搓盘、教程、推子、频率响应、内存回收和普通播放恢复。会话检查替换了 Apple I/O 与服务，使用真实 DJSession、Swift 桥和 C++ 渲染器。
- +8% 保调的 880 Hz 信号测得 880 Hz。±8% 的非整帧循环连续超过 12 圈，音高、边界能量和位置检查通过。左右分离脉冲每组对比 13 个拍点，120 对 112、125、129 BPM 的最大起音偏差分别为 0.272、0.317、2.426 ms。
- `Tests/DJ/ControlRace.cpp` 并发发送 32,768 条控制命令，4,096 个释放请求全部确认。普通、AddressSanitizer 加 UndefinedBehaviorSanitizer 和 ThreadSanitizer 构建通过。用 GCC 14.2 分别加 `-O1 -pthread -fsanitize=address,undefined -fno-omit-frame-pointer` 和 `-O1 -pthread -fsanitize=thread` 编译该文件与 `MeloDJ.cpp`，包含目录为 `vendor/AudioStreaming/Sources/MeloDJ/include`。压力测试的内存和未定义行为检查也通过。检查器运行时间不纳入性能表。

最后一次完整运行的回调计时如下。每档 2,000 块，44.1 kHz，未观察到渲染循环中的 C++ operator new 调用。虚拟机上按帧长计算超时，不等于测得硬件爆音。

| 帧数与负载 | 单块预算 | P99 | 最大耗时 | 超时块数 |
| --- | ---: | ---: | ---: | ---: |
| 512 双轨保调 | 11.610 ms | 1.945 ms | 3.584 ms | 0 |
| 256 双轨保调、搓盘与双通道调节 | 5.805 ms | 1.360 ms | 3.504 ms | 0 |
| 128 同上 | 2.902 ms | 1.485 ms | 5.116 ms | 7 |

相同渲染代码前两次的超时计数依次为 0/0/0 和 0/1/2。小缓冲尚未稳定验收。调试时优先用 Instruments 的 Audio System Trace 对照实际路由帧数和变速重新定位开销，不以平均耗时替代最坏情况。

## 下一轮真机检查

先调低音量，将压缩包解压。在「本地音乐 → 添加音乐 → 导入音频文件」选择四段 WAV，关闭随机并从 01 开始。仅使用自制测试信号或明确有权使用的本地媒体。

- 比较冷启动、缓存命中和取消准备，检查前台、后台、耳机拔出、蓝牙切换、来电和退出后普通队列、进度、收藏、歌词及原音效状态。
- 观察两次自动交接、无拍曲顺接、当前封面和标题切换、暂停冻结。分别记录自动识别与手动校正结果。确认切换来源时已响起的轨道不被切断，待播列表排除旧推荐。真实账户的全量收藏、在线权限和推荐仍需用户授权环境验证。
- 在 iPad 横屏同时拖两盘和推子，在 iPhone 双方向检查滚动、切换轨道、8 个记忆点、教程和减少动态效果。长时间双轨变速、频繁切换及低内存场景需实测。未验证 AirPlay、蓝牙端到端延迟、Watch 遥控以及真机签名安装。
