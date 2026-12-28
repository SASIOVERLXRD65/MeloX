# MeloX 音效交接记录

## Phase 3 接收记录与验收入口

本节覆盖下文早期交接中的状态、模型接口和验证缺口。后文保留 Phase 1/2 原始记录，方便复现。

- 开发分支 `dev/audio-phase3`。基线 `73ef49bd95d3a74e868c475927cd7289164b9f5c` 与原交接 `cf2da6043eff7c1c1f64c9df4e07a28207c642be` 的差异仅有 codemagic.yaml。接收时工作区干净。根据用户提供的验证记录，前两阶段已通过 Codemagic M2 和 Xcode 27.2，[Phase 2 运行](https://codemagic.io/app/6b31d0f7d35a7279505f3fd9/build/6b31da2a2ec2fb6a1d46559f) 用时 8 分 31 秒。该结果不覆盖 Phase 3。
- 独立实现提交 `58a74d255d02b0903f896e9e313277ca90f1a32f`。未更改版本号、主分支或前两阶段分支。当前只准备测试，禁止以此记录作为发行或签名验收。正式发行仍需用户确认。没有 DJ 相关变更。
- [模型与许可、数值验证、测试素材、性能和复现](MOOD_MODEL.md)。模型与 Apache 2.0 全文在 MeloXShared/Playback。现有智能音效、十段 EQ、BeatNet、自动混音、渲染和峰值保护仍由原有代码负责。

### 操作和数据流

1. iOS 打开设置 → 播放 → 音效 → 智能音效。macOS 打开播放设置 → 音效 → 智能音效。成功加载本地 Core ML 模型并核对版本、输入输出后，才出现「AI 情绪调音」。默认关闭，开关保存在 `effects.mood.enabled`。沿用强度、临时原声 A/B、清理缓存和恢复默认。两端项目许可页可查看 Google YAMNet。
2. `AudioEffectStateManager.checkMoodModel()` 在独立 actor 上预检。每个 `AdaptiveDeck.parameters(active:warmth:)` 先提供 Phase 2 实测结果，选择开启且 Phase 2 特征就绪时才调用 `startMoodIfNeeded()`。不等待模型再起播。每个 deck 独立持有结果，当前歌曲按 ID 查找，避免混音过程中共用一个标签。Apple Watch 维持原控制路径，没有在表端运行模型。
3. 包内 `AudioAnalysisCache.shared.mood` 持有 `MusicMoodAnalyzer`。其 `analyze(_:songKey:) async throws -> EmotionInput?` 先检查模型与缓存，再由 `DSPProcessingGraph.moodPatches()` 和 `predict(_:)` 串行推理。模型 CPU 执行，无上传、付费 API 或渲染线程推理。三窗独立分数由 `MoodEvidence.resolve(_:)` 处理，证据不足返回 nil。换曲、禁用、重绑定和销毁取消任务，FFT、重采样、单窗推理间和写缓存前检查取消，主线程还要匹配 graph 身份。正在执行的单次同步 Core ML 调用不会被强行中止。
4. 新缓存 `melox.mood.scores.v1` 最多 128 条，以模型版本加原 Phase 2 键区分。缓存三窗各七个分数，包括有效但证据不足的结果，重新解释时无需再次推理。无 ID 不落盘。失败不落盘。缓存仅保存数值与键，保留原 Phase 2 同 ID 同质量换源局限。清理操作同时清除两种分析缓存，当前已应用效果可继续使用。任务在等待样本时若清理缓存会丢弃旧请求。
5. `IntelligentSoundEngine.decide(_:beatBPM:genre:warmth:emotion:)` 先计算 Phase 2，再调用 `blend(_:features:weight:emotion:)`。只在版本正确、证据至少 0.60、两轴均有效时使用。结合分带能量与已有曲风处理权重，单段 EQ 改变量上限 0.53 dB，最终仍限 ±2 dB。动态低频、展宽、混响最多为 0.34、0.18、0.065，原压缩和峰值保护不变，不增加前置增益。原 32 ms 平滑和强度映射继续生效。缺失、异常、低电量或严重热状态阻止新的推理。资源恢复后如本曲未重试，可重新进入音效页或重开开关。首段静音或缺乏代表性可能使整曲沿用 Phase 2。

### 验证结果与下一步

- 基线及当前分支的 MeloDSP 构建、`bash Tests/Audio/run.sh` 主机信号测试通过。Linux Swift 6.2.4 验证前处理、低证据回退、缓存版本和歌曲隔离、取消、情绪融合边界、真实渲染输出与原有 DSP 测试。Apple SwiftUI 文件做了语法解析，尚未完成 Apple 类型检查。独立 NumPy 网络验证和 25 段公有领域录音的测量见模型记录。7 段启用微调，18 段输出与 Phase 2 完全一致，没有人工准确率结论。
- 扩展测试发现 `Tools/Tests/test_playback_song_switch.py` 的测试替身缺少原引擎已使用的 identifier 参数。只补齐替身并增加 ID 断言，两端各 16 种场景通过。Linux 运行 `python3 -m unittest discover -v -s Tools/Tests`，14 项中 6 项直接通过，覆盖歌手分页、完整播放队列、切歌、收藏、离线公告和输出标签、随机播放核心。另以本地 swiftc 直接运行桌面歌词同步测试体通过。其余受 xcrun、AVFoundation、SwiftUI、OSLog、CryptoKit 等环境限制，不能算全套通过。
- Codemagic 选 `dev/audio-phase3`，两个手动工作流二选一。仅验证选 `audio-phase3`。需要包选 `audio-phase3-watch-ipa`，同一次运行先验证再打包，无需重复启动。沿用 M2、Xcode 27.2 和 Metal 预检。验证含实际 Core ML 编译、七项数值对照、取消测试、两端 Debug 构建、模型和许可资源检查、14 项回归。通过后校验同一 SHA 和干净工作区，调用既有未签名脚本；两种包检查 ZIP、来源、载荷、签名、依赖、模型、许可及 SHA256，仅保留 Watch 测试包和校验文件、日志。YAML schema、Shell、内嵌 Python 和构造的异常包拒绝逻辑在 Linux 已检查。未触发远端任务。
- 仍须核验 Apple 模型加载、内存、功耗、实际延迟、UI 入口、切歌取消、开关重启、原声对比、低电量恢复、在线播放、缓存、后台、歌词进度、混音、外部路由和 Watch 遥控。未有第三阶段真机或试装结论。未创建 Release、Tag 或正式下载链接。

---


## 状态与追溯

开发分支 `dev/audio-phase1-2`，从 `dev/pre-audio-controls` 的 `a30d251919189313b73fbf16c087b785b78db132` 分出。写本文前工作区干净，代码已推送。原基线 run 52125497790 的测试只覆盖基线。没有取消或重跑该构建。

| 节点 | SHA |
| --- | --- |
| Phase 1 音效中心和渲染 | eba23a810dfdcac5494f3d84d7489aec792db89a |
| Phase 2 本地分析与决策 | 46427857a501fbc1bd364a2eb9a940124c44da2c |
| 自适应输出测试 | 183f62d762e52664d3e6c6f63fcecb45c26a7360 |
| 低频滤波器精度修正 | 7bcda695a848e414a7a03a909221305ae981df49 |
| Apple 验证入口 | 5c766743936ae9a88fb877e42a5357e04514e81a |
| 电平匹配与频响验证 | 1ddca6ee6419c38176cce669f847e81ca8d98f2b |

保留工程版本。iOS、Watch 与扩展的 MARKETING_VERSION 为 2.0，工程构建号含 9110401、9110601，桌面为 0.6.1 (9100601)。基线 IPA 工作流临时写入的 1.6.2 (9110604) 不代表本分支版本。没有正式 Tag、Release、签名或 IPA。两个阶段均为 Linux 通过的开发提交，尚未通过 Apple 验收。不要以首个阶段提交替代含精度修正的最新代码。

## 播放与设置

- iOS 从设置 → 播放 → 音效 → 高级自定义均衡器进入。桌面播放设置在原均衡器上方展示音效区。共享视图与状态在 `MeloXShared/Playback/AudioEffectCenter.swift`。系统配色、减少动态效果、选择触觉和可用系统的玻璃样式由 SwiftUI 提供。波形图标表示开关状态，不展示测量频谱。新增文案为中文。
- `AudioEffectStateManager.shared` 在 MainActor 保存 effects.mode、effects.amount、effects.warmth。智能模式是持久化选择之一。对比临时旁路。首次读取没有新键且 melox.equalizer.isEnabled 为真时选自定义 100%，其余默认原声 50%。恢复音效不会删旧频段或预设。旧曲线数值保留，新滤波器和原 AVAudioUnitEQ 频响可能有差异。
- 两个应用根目录 MeloX、MeloXDesktop 下，`Core/Playback/Session/PlayerStore.swift` 把歌曲 ID 传给 `Engine/AudioPlaybackEngine.load(_:identifier:startAt:autoplay:)`，再到 `Engine/AudioPlaybackDeck.load(_:identifier:startAt:autoplay:)`。自动混音沿用 incomingSong.id。每个 deck 独立拥有播放器和分析上下文，`Equalizer/AudioEqualizerProcessor.attach(to:)` 保留三段自动混音 AVAudioUnitEQ，refresh() 向该播放器提交目标。两个 deck 分别平滑过渡，不把新歌的参数直接写进旧歌。手动选择更新所有活动 deck。各自保护峰值，最终多路叠加仍需实测。
- 下列包路径相对 `vendor/AudioStreaming/Sources`。`AudioStreaming/Streaming/AudioPlayer/Processors/AudioPlayerRenderProcessor.swift` 的 inRender(inNumberFrames:) 从解码输入复制实际帧供分析。AVAudioEngine 的混音、速率、AutoMix EQ 后，普通输出在 render(inNumberFrames:ioData:flags:) 处理，桌面离线渲染在同目录 AudioPlayer.swift 的 sampleOutput.append 前处理。普通路径在主混音器音量后，桌面在采样缓冲音量前，压缩响应可能不同。只处理交错 Float32 单双声道、8–192 kHz。其他格式直通。独立 Watch 播放器没有移植此处理器。
- `AudioStreaming/Effects/Effects.swift` 中 SoundEffectPreset.parameters(eq:trim:) 生成 SoundParameters。DSPProcessingGraph.apply(_:strength:) 在主线程映射强度，EQ 和音色按正弦曲线，压缩、混响和饱和按比例，前 20% 加入干湿过渡。render(_:frames:) 调用 `MeloDSP/MeloDSP.c` 的 mx_render。顺序为前置增益、十段峰值 EQ、动态低频与齿音控制、双声道联动压缩、Mid/Side 展宽、饱和、反馈延迟混响、慢速 RMS 补偿、软限幅和旁路混合。高保真仅保护峰值。自定义、深夜和高保真关闭自动补偿。
- C 层单控制写入者和单渲染读取者通过原子三缓冲交换参数。滤波器双精度，约 32 ms 时间常数。控制端 EQ 和增益限 ±12 dB，自适应 EQ 限 ±2 dB。压缩上限 0.84，低频 0.7，展宽 -0.3 至 0.5，混响 0.24。补偿系数 0.80–1.16，湿声在 0.94 开始软限幅。旁路稳定后原样返回。此为采样峰值保护，未测 true peak。DSPProcessingGraph 的 @unchecked Sendable 依赖单读写者和采集后不可改写的 PCM。新增渲染代码不加锁、不分配、不读写磁盘、不推理。原播放器的锁仍存在。

## 特征与决策

`MeloXShared/Playback/AdaptiveDeck.swift` 的 bind(_:id:source:rate:) 在换歌时 reset() 取消任务。parameters(active:warmth:) 仅智能模式请求分析，未就绪保持原声。mx_capture 每个图最多留前 8 秒实际播放帧，固定数组上限 2,048,000 字节。按 ceil(输入率/32000) 帧分组平均，分析率为原率除以该步长，单声道复制。未做高阶抗混叠，短曲、静音开头、拖动、强混叠和非代表性片段是局限。当前每个图即使非智能也采集，以便中途启用。智能模式等待时每 2 秒检查一次内存就绪位，换歌、关模式取消，分析完成校验图身份。Task.detached(.utility) 执行 DSPProcessingGraph.analyze()，取消传递到每个 FFT 窗。

`AudioStreaming/Effects/Analysis.swift` 的 AudioFeatureExtractor.measure(_:rate:) 返回 AudioFeatures?。1024 点 Hann、步长 256、两声道功率相加。low/mid/high 对应 250 Hz 以下、250–4000 Hz、4000 Hz 起的功率占比。centroid 与 85% rolloff 为 Hz。rms 和 peak 为满幅线性值，rangeDB 为短时 RMS 的 P90/P10 分贝差。loudnessDB 为三带加权近似值，不能标为 LUFS。correlation 为双声道归一化互相关。transient 为最大正向能量幅度变化相对 RMS，density 为每秒检测起音数。bpm 可空，基于起音自相关，beats 为估计节拍秒数。已有 PlayerStore.analyzeCurrentSongBeats() 成功时用当前歌曲 BeatNet BPM 覆盖决策节奏，不额外触发模型。没有将节拍当曲风或情绪。

`AudioStreaming/Effects/Adaptive.swift` 的 AudioAnalysisCache actor 保存 UserDefaults 的 melox.features.v1 JSON，键为歌曲 ID、比特率、格式、采样率、本地标志，最多 128 条。无 ID 不持久化。清理增加 generation 拒绝旧写入，已加载的当前效果保留。格式变更应递增键版本并重算，不兼容数据视为未命中。相同 ID 同质量换源或本地文件被替换存在陈旧风险。音乐 URL、PCM 不持久化到该缓存。

IntelligentSoundEngine.decide(_:beatBPM:genre:warmth:emotion:) 根据实测分带、动态范围、峰均比、节奏密度、频谱质心、相关性和偏好生成参数。人声为中频启发式，未做人声分离。仅尝试读取本地 AVAsset 的曲风字符串，Song 无通用曲风字段。无标签依实测处理。古典保留声场，爵士与 R&B 减少处理，摇滚控制高频，电子和嘻哈调整低频，密集或已压缩信号不追加动态压缩。

## 复现与验证缺口

1. Debian 13 x86_64，Swift 6.2 和 C11。仓库根目录运行 `swift build --package-path vendor/AudioStreaming --target MeloDSP`、`bash Tests/Audio/run.sh`、`git diff --check a30d251 HEAD`。两阶段独立合成测试通过，最新还验证了精度、电平和输出差异。修改的应用 Swift 文件用 swiftc -frontend -parse 分平台语法解析。没有完成 Apple SDK 类型检查。
2. 最后一次模式矩阵约 1.24 秒，覆盖 44.1/48/96/192 kHz，含生成音频及旁路验证。合成 95/6000 Hz 的质心约 96.57/5998.70 Hz，120 BPM 估计 119.68。两组参数对同一输入的平均绝对差 0.0457。31.25 Hz +6 dB 在 44.1/96/192 kHz 均约 +6.00 dB。1 kHz 电平补偿残差约 0.005 dB。另测极端增益、非有限输入、单声道合成、切换边界、缓存重读和取消。数据仅为主机离线基线，不表示设备 CPU、续航或无爆音验收。
3. `python3 Tools/Tests/test_smart_shuffle.py` 的随机核心通过，歌词用例缺 OSLog。桌面 `python3 Tools/Tests/test_desktop_automix_handoff.py` 缺 AVFoundation。Actions 推送无运行记录。对开发分支执行 `gh workflow run smart-shuffle-ios.yml --ref dev/audio-phase1-2` 返回 HTTP 422，Actions has been disabled for this repository。未改仓库设置。恢复后先检查重复运行，再用此命令触发 audio-validation.yml，矩阵分开验证 Phase 1 和当前代码，使用 xcode-27，构建 MeloX Desktop 和 MeloX，不发行。旧基线由独立 ref 管理。
4. 仍需通过应用设置入口进行真机开关、动态文字、颜色、重启迁移、缓存清理、歌词定位、拖动、随机推荐、收藏、后台、双曲混音和无缝切换测试。比对在线、下载、缓存、蓝牙/AirPods、有线、扬声器、AirPlay、Watch 遥控。录取最终设备信号检查峰值、切换噪声、延迟、掉帧和电量。完成全量回归后才能按原要求更新文档、许可、公告、版本、双包和 SHA256 并发行。

## 后续接口边界

EmotionInput 仅预留 modelVersion、confidence、label?、valence?、arousal?。当前决定函数忽略可选情绪输入，缺失或空版本零置信度回退已测。没有模型、下载、推理或 UI。须待明确授权才可继续。届时先审查许可证、权重再分发和隐私，再独立验证置信度与缺失结果回退，将可选输入交给现有 decide，沿用同一安全限幅、平滑和取消机制。验收需覆盖离线、低置信度、取消和设备性能，确保无结果时与本阶段一致。保留 AudioStreaming 原许可证及 BeatNet 既有许可约束。本轮未引入第三方算法库或模型。
