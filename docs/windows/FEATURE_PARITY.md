# Windows 11 x64 移植矩阵

基线 d75e91ce7fd9e8d85cbdd44f420321d7a0df30c7。按交接，Codemagic 已通过 Apple 实机框架推理、双平台编译、14 项回归及带 Watch 未签名包验证。Linux 复跑 Tests/Audio/run.sh 到 C 编译和模型校验通过，缺 swiftc。以下目标全部待 Windows 验收，文件索引仅用于追踪，不能证明功能已接入。

|阶段及源码入口（默认 MeloXDesktop）|Windows 目标|验收条件|
|---|---|---|
|A DesktopRootView.swift、Features/Sidebar、Settings、Onboarding|App / WinUI 3、AppWindow、Mica、Composition|启动、左右交通灯、系统菜单、贴靠、F11 恢复、主题、高对比、中英、跨屏 DPI、引导与首页设置|
|B Core/Networking/NeteaseAPI.swift、+Home、+SearchSuggestions、+IntelligenceMode|Services / 官方认证、推荐、每日、发现、漫游、雷达、心动、五类搜索、联想、榜单、分类、新歌、详情、相似续播|有效、失效、限权会话与离线重试|
|B NeteaseListenTogetherAPI、NeteaseSocialAPI、Features/SongRecognition、Messages|Services / 一起听、识曲、评论回复、关注、私信、分享|双端同步、拒绝麦克风、撤销授权|
|B +PlaylistManagement、+UserPlayRecords、+Podcasts、Core/Cloud、Library|Library / 收藏、13pt 星标、歌单增删、历史、主页、网盘、播客|回读服务器、切账号隔离|
|B Core/Downloads、LocalLibrary、Playback/Queue、MeloXShared/Playback/CloudShuffle.swift|Media / 本地及授权流、全档音质、批量离线、排序、智能与普通随机、循环、进度、音量、恢复|过期链接、损坏、重启、快速切歌、长按与右键|
|B Core/System、Notifications、Playback/Session|Integration / SMTC、托盘、媒体键、设备路由、迷你窗|锁屏、蓝牙断连、休眠恢复。AirPods 私有控制、Watch、灵动岛、AirPlay 无直接对应|
|C Core/Lyrics/LyricParser.swift、Features/Player、MeloXShared/LyricsRenderer|Lyrics / LRC、YRC、伪逐字、TTML、翻译、罗马音、提前量、分享、悬浮、全屏、EVA、天际、PV、封面光影|播放时钟驱动，拖动、长音、间奏、反向弹簧、混音切换录屏与 Mac 对照|
|D Core/Playback/AutoMix、Analysis、MeloXShared/Playback/AdaptiveDeck.swift|Engine / Media Foundation 解码、WASAPI 双 deck、节拍速度匹配与固定淡化分离|中止、换设备、跳转只推进一次|
|D MeloXShared/Playback/AudioEffectCenter.swift、vendor/AudioStreaming/Sources/MeloDSP|DSP / C ABI 单写单读、九模式、十段 EQ、A/B、偏好、重置、PCM 特征与曲风融合|合成信号、32ms 平滑、采样峰值、零置信度回退、清缓存|
|D Tests/Audio/MoodChecks.swift、docs/audio/MOOD_MODEL.md|Inference / CPU 本地 YAMNet，默认关闭，加载后才显示|七分、六类、阈值与原向量比较，缺模型或低证据回退二阶段|
|E Core/Updates、RELEASE_NOTES.md、build_macos_dmg.sh|Windows 独立更新公告与检查、x64 包及 SHA256|安装卸载、普通机及高刷机、帧时间、资源、长播计时|

## 边界与许可

UI 经领域状态调用异步服务，切歌取消旧任务并核对代次。缓存按用户、歌曲、版本隔离，迁移先备份再事务提交。凭据仅限系统保险库。渲染线程只收预分配 PCM 与原子参数，分析在后台。GPLv3 主项目，AudioStreaming MIT 保留 NOTICE，PV Tool 非商业模板隔离。YAMNet v1 Apache 2.0 须从原权重核哈希并重做转换，禁止直接执行 Core ML。BeatNet 模型按 BeatNet-NOTICE.md 标注 CC BY 4.0，代码另审，未核实不分发。排除 DJ。

### 接口复核

- Core/Settings/Playback/MusicQuality.swift 保留 128000、320000、flac、hires、jyeffect、sky、jymaster 七种持久化值。NeteaseAPI.swift 中 playbackSource 与 downloadSource 分开，播放回退不能授予下载权限。
- AutoMixDeckTransitionController.swift 的 prepare、cancel、reset、pauseAll、resumeIncomingIfNeeded、finishIfOutgoingEnded 要覆盖双 deck 取消与尾帧竞争。AutoMixTempoEnvelope 与 AutoMixFadeEnvelope 分开检查。
- Core/Lyrics/LyricParser.swift 先 YRC 后 LRC，翻译与罗马音分别经 attachSecondaryLyrics 对齐。DesktopNowPlayingLayout.swift 展开参考 1200 × 768，歌词顶部留白 40。
- vendor/AudioStreaming/Sources/AudioStreaming/Effects/MoodFrontend.swift 和 MusicMood.swift 对应 MeloXWindows/Inference/MoodFrontend.hpp、MoodEvidence.hpp。独立 Linux 测试通过，尚未接入 Windows 应用。

### 开发检查点对照

下表只记录已编写的行为或确认的差距，不能从编译成功推导实际桌面效果。

|源码与行为|Windows 入口或空缺|测试与限制|
|---|---|---|
|Features/Player/DesktopPlayerMotion.swift，进度展开 130ms、收起 170ms、音量 250ms、展开播放器 300ms|App/Transport.cs 提供基础拖动与独立音量|未实现相同缓动，待录屏反向中断|
|App/DesktopRootView.swift、Features/Sidebar/DesktopSidebar.swift|App/App.xaml.cs 左栏、队列、底栏、左右交通灯|1001ddb 启动遇到缺少画刷，ba6a792 移除依赖。系统菜单、贴靠及失焦仍待桌面验证|
|Features/Player/DesktopFloatingLyricsWindow.swift、DesktopMiniPlayerWindowConfiguration.swift|仅 App/LyricPane.cs 侧栏|独立窗口、置顶、鼠标穿透、迷你模式未做|
|Core/Lyrics/LyricParser.swift|Lyrics/Timeline.cs 多时间戳、行时长、YRC 绝对毫秒、时间二分查找|.NET 合成文本通过，未解析 JSON 署名或翻译|
|MeloXShared/LocalMusic/LocalMusicFolderScan.swift|App/App.xaml.cs 系统文件多选|未实现文件夹重扫、变更元数据和队列引用维护|
|Core/Downloads/DownloadDatabase.swift、DownloadTransferClient.swift|无|待实现事务读写、按权限下载、取消和恢复|
|Features/Account/DesktopLoginView.swift、Core/Networking/NeteaseDirectClient.swift|无|待实现官方登录、凭据保护及登出清理|
|Features/Search/DesktopSearchView.swift|无|目录、个人库、插件来源分开，需取消旧搜索并防止过期联想覆盖|
|Core/Networking/NeteaseListenTogetherAPI.swift|无|创建房间、邀请、列表与指令上报、心跳、离房待验证|
|Core/Networking/NeteaseSocialAPI.swift|Services/Messages.cs、App/Messages.cs 只读列表与历史，合成解析已测|真实登录待验，联系人、发送及动态分享未接入|
|MeloX/Shared/Media/FavoriteSongIndicator.swift、Tests/Updates/FavoriteIndicatorChecks.swift|无|收藏状态星标与布局待对照|
|vendor/AudioStreaming/Sources/AudioStreaming/Effects/Effects.swift|Audio/Graph.cs 对接原生符号及九种预设|仅测试程序集，未进入实际设备回调|
|Tools/BeatNet/convert_beatnet.py、MeloX/Resources/Models/BeatNet/BeatNet-NOTICE.md|无|CC BY 4.0 模型归属 Mojtaba Heydari，原代码许可须独立核验，不加载 Apple 包|
|MeloX/Features/Player/TextPV、MeloXDesktop/Core/Settings/Lyrics/TextPVPreferences.swift|无|受 MeloX/Resources/PVTool-LICENSE.txt 约束，未复制或分发|

### 阶段 B 第一批覆盖（取代上表同项的空缺状态）

|原始入口|Windows 实现|当前限制|
|---|---|---|
|MeloXShared/Account/NeteaseLoginSession.swift、NeteaseQRSignInView.swift|Services/Netease.cs、App/Catalog.cs 直接向网易云申请二维码，800–803 轮询，803 后要求 MUSIC_U 并复核 account.id|仅验证匿名申请。本人扫码、过期恢复、账号切换、退出待验；未接网页备用登录|
|Core/Networking/NeteaseDirectClient.swift、NeteaseAPI.swift|Services/Netease.cs 复用 EAPI 请求契约，目录仅发往官方 HTTPS 主机；会话和媒体源分离|未覆盖所有兼容回退，异常不输出原始请求和票据|
|Features/Search/DesktopSearchView.swift|App/Catalog.cs 歌曲、专辑、歌手、歌单、播客切换和详情|搜索每次请求 30 条，播客节目请求 50 条；尚无联想、分页和插件源|
|MeloXShared/Playlists/NeteaseAPI+PlaylistOrder.swift、Core/Networking/NeteaseAPI.swift|发现、每日推荐、我的歌单、喜欢列表、喜欢及取消写后再读取|歌单仅内嵌曲目，收藏列表最多 100 首，用户歌单请求上限 2000。未完成全量加载、编辑或专辑与歌单收藏|
|Core/Settings/Playback/MusicQuality.swift|App/Playback.cs 七档音质，选择对下次请求生效。只接受服务端返回的匹配歌曲 ID、可用状态、许可域名，拒绝试听标记|未登录及会员档位的实际播放、返回音质显示、切换中连续播放待验。没有下载路径|
|Core/Playback/Queue、Session|App/Playback.cs 本地和在线混合队列，选中播放、上移下移、删除、定期及关闭保存、下次手动续播；系统 MediaPlaybackItem 元数据和媒体命令|未实现智能随机、循环、设备选择、封面、托盘和迷你窗，SMTC 真机待测|
|Core/Storage、AppSettings|App/PrivateStore.cs 当前用户 DPAPI，临时文件加密后替换。仅保存必要会话字段、歌曲标识与显示信息、本地文件路径、队列和播放位置|未缓存音频和临时播放 URL。状态版本 1，缺失文件跳过，恢复数量上限 2000，尚无版本迁移与多实例争用测试|

### 阶段 B 第二批与 C 起步

|Mac 依据|Windows 实现|测试边界与差距|
|---|---|---|
|NeteaseAPI+PlaylistManagement.swift|Services/Library.cs、App/LibraryActions.cs 通过原有 WEAPI 创建和删除，EAPI 增删曲目。仅向当前账号自建歌单提供编辑入口，删除要求确认|未登录阻断已测，未向真实账号写入。未实现歌单重排与收藏歌单|
|NeteaseAPI.swift 的 playlist、songDetails|搜索按 30 条翻页，歌单按 trackIds 分组每 100 首回查并恢复顺序。更多菜单显示歌曲详情|无 trackIds 时只显示内嵌曲目。专辑、歌手热门、播客详情仍为列表，缺 Mac 头图和完整分页|
|Core/Downloads/DownloadStore.swift、DownloadStorage.swift|独立下载授权，单曲或当前页串行请求。按账号、曲目、音质命名，临时文件校验长度、类型及可用的服务端摘要后替换，DPAPI 保护索引。支持取消、删除、重下和本地播放|只测模拟授权和合成 WAV。禁止流地址代替下载、拒绝试听和重定向。单文件上限 1 GiB。不含自动流缓存、断点续传、空间配额、后台跨进程恢复|
|DesktopNowPlayingLayout.swift、DesktopMiniPlayerWindowConfiguration.swift|App/PlayerViews.cs 左侧封面和标题，右侧歌词或队列；F11、Esc、CompactOverlay，共用播放会话|本地封面依赖系统缩略图，缺在线封面、动态取色、迷你窗口位置与尺寸偏好|
|NeteaseAPI.swift 的 neteaseLyrics、LyricParser.swift、LyricInterludeTimeline.swift|授权曲目播放时再请求歌词；LRC 缺逐字时间时按字素平均切分，翻译和罗马音取邻近行，提前量 ±3 秒。按媒体位置计算抬升和当前字，Composition 行焦点弹簧|合成时间序列覆盖回跳、字素、长音、倒计时。450 毫秒对齐窗口、弹簧和倒计时为首轮近似，缺错峰、遮罩、辉光、滚动居中、桌面歌词、EVA 和 PV|

### C1 长歌词

依据 MeloXDesktop/Features/Player/DesktopLyricsScrollView.swift 的共享行锚点与 Core/Settings/Application/AppSettings.swift 的默认值和范围。Windows 的 Lyrics/FocusScroll.cs 使用当前滚动偏移和实际行高计算目标，App/LyricScroll.cs 在渲染帧中向目标靠近，可从当前呈现位置反向。侧栏提供 5%–80% 的会话内滑块，默认 25%。长列表预留首尾空间，四行以内保留 B2 的短列表布局。手动保持 2500 毫秒及指数缓动是本轮 Windows 取值。尚缺 Mac 版不同歌词样式的遮罩安全区、动态错峰、焦点比例持久化与高刷实测。

### C7 修订

| 原版路径 | Windows | 边界 |
| --- | --- | --- |
| MeloXShared/Account/NeteaseWebSignIn.swift | App/Catalog.cs、Services/Netease.cs | 系统浏览器只打开固定官网和严格匹配的安全页。未转移浏览器会话，无已核实 OAuth 回调。 |
| MeloX/Features/Home/HomeRecommendationFeed.swift、MeloXDesktop/Core/Networking/NeteaseAPI.swift | App/Home.cs、Discovery.cs、Catalog.cs | 真实元数据、分类、歌单与已载入收藏过滤。热播按上游标题匹配，首屏数据有数量上限。 |
| MeloXDesktop/Features/Player/DesktopLyricsScrollView.swift | App/LyricPane.cs、LyricDepth.cs、Lyrics/Motion.cs | 逐字空隙与回跳按媒体时钟重算，焦点旁行仍为栅格近似。 |
| MeloXDesktop/Core/Playback | App/Playback.cs、PlayerViews.cs、Stage.cs | 服务报告音质、封面取色、自动连播开关。未接入双 deck 或 DSP 实时渲染。 |

### C8 本地 PCM WAV

- vendor/AudioStreaming/Sources/AudioStreaming/Effects/Effects.swift → Audio/Graph.cs、WaveDeck.cs、App/WaveSource.cs。真实 C DSP 在受支持本地文件上按需供给 MediaPlayer，原声与八个非智能模式，实时强度、十段 EQ 和临时旁路。Phase 2/3、自动过渡、压缩格式与在线源尚未接入此处理链。
- MeloXDesktop/Core/Lyrics/LyricParser.swift → Lyrics/Annotation.cs，译文和罗马音跨时轴按原文传递。长句、逐字及滚动见 App/LyricPane.cs 与 LyricScroll.cs。仍未实现全部逐字辉光、TTML 与多轨样式。
- MeloXDesktop/Features/Player/Queue/DesktopQueueRow.swift 与 DesktopQueueMetrics.swift → App/Stage.cs。独立虚拟滚动、在线与本地封面、播放、上移、下移和移除非当前项。

- C14 设备选择与自检见 App/AudioRoute.cs、WaveProbe.cs。会话范围见 Services/Netease.cs。无硬件验收，在线仍直放。

- C14 首页、发现、歌单与收藏见 HomeSections.cs、Discovery.cs、CollectionView.cs。播客目前精选频道，未覆盖订阅管理。全量搜索分批拉取，缺失项按服务返回提示。

#### C15
- DesktopSongRecognitionView / NeteaseAudioFingerprintGenerator → App/Recognition.cs、Fingerprint.cs、Services/Match.cs。单次麦克风识曲，MIT 运行时及许可随包，真实匹配待验。未移植连续和系统音频源。
- DesktopSynchronizedLyricText → Lyrics/Motion.cs、App/LyricPane.cs。逐字透明度采用 0.64、0.76 至 1 的媒体时钟曲线。高对比、减少动态保留降级，未声称辉光一致。

C15 Windows CI 52427292148 通过右上入口和原版 WASM 离线合成信号非空指纹。未测试真实录音和网络匹配；真实设备输出与授权仍待验证。

#### C16
- LibraryStore / LibrarySongsView → Services/Collections.cs、App/CollectionView.cs。喜欢歌单顺序及反序、全量搜索和分页，未返回顺序时仅能用服务备用列表。
- DesktopLocalLibraryView / LocalMusicArtworkView → LocalMusic.cs、LibraryRows.cs。歌曲列表、文件和目录、搜索排序。专辑墙、监视目录未接入。
- MusicQuality / DesktopPlaybackControls → Services/Netease.cs、Playback.cs、PlayerViews.cs、Stage.cs。音质详情独立，主界面仅显示已返回的档位，保留选档与降级行为。

#### C17
- NowPlayingLyricsPage → LyricSweep.cs、LyricDepth、LyricScroll，独立原生字符位置和遮罩。时钟来自 MediaPlaybackSession，保留减弱动画、手动浏览、翻译及罗马音。TTML 支持局部子集，未复制 AGPL 实现。上游视觉参考 https://github.com/kmgcc/melismakit-ios 和 https://github.com/kmgcc/melismakit 。
- Stage / AudioRoute：收起右面板后居中、下置音量滑杆与系统输出选择；队列算法单独推进。

C17 队列：播放前缀与重复位置、三策略、两维偏好、历史与顺序恢复、循环、相似续播、当前与接下来、拖动和下一首。原版 SmartShuffle.swift 评分已移植，未接 BPM 生产数据。续播要求已登录，未以真实账户测试。AutoMix 仍不可选。

C17 (97c7149) 已在 Windows 52456000777 核验居中封面、待播队列、模式及歌词测试帧。队列原生拖放手势、真实账号续播、双声部同时逐字、实际输出音量及高刷仍待验。

C18 规划层 Audio/MixPlan.cs + Tests/Domain/MixChecks.cs 仅合成回归，尚未实现播放器双路渲染。

C18 安装版已验证指针拖动、键盘和 MediaPlayer.Volume 同步。无音频端点，未试听。

C19 双路固定交叉淡化仅音效自检。PCM 同速同格式，非在线、非压缩、非智能切歌。

C19 普通队列增加一次性双曲 WAV 命令，合并时间轴。不支持在线、压缩格式、自动接续多次混合、变速和节拍对齐。

云端 C19：本地 MF 压缩预解码、许可源 PCM WAV 单窗口读取接入一次性固定交叉。仅回环合成数据，线上压缩、变速、真实出声和智能选点待验。

云端 ac50617 后续：修复双曲 B 歌词点击误跳 A。进度条和锁屏仍为合并时间，点击歌词按当前曲，需设备核对真实定位。

云端第一阶段：歌单、收藏、每日推荐源上下文，侧栏队列与沉浸行复用，官网会话与相似续播。对照 MeloX/Core/Playback/Session/PlayerStore.swift play、playAll、appendAutoplayRecommendationsIfNeeded。

* 1957e68 · Stage.cs + ShufflePad.cs → QueueOrder.Randomize → SmartShuffle.Order。对应 iOS ShufflePreferencesSheet.swift（8b75caf0）。二维偏好、前缀保留、共享模式存储已接，安装版面板回归 52553106889。实体输入、音频端点与高刷未验，详见 PORTING_HANDOFF。

* `dev/windows-dj` 独立功能，来自 ac23222。App/DjDesk、DjVinyl、DjSleeve、DjMode、Audio/DjGrid、DjPreview 复用 QueuePair/OverlapDeck。仅本地可解码同规格每两首配对，按稳定瞬态网格和真实 PCM 交叠区混合，无法对拍时明确回退，不提供调性/小节/保调变速/手动双 Deck。83388a8 安装回归 52562625935，出声、高刷及设备计时未验。推荐来源与保调试验状态见 PORTING_HANDOFF。
