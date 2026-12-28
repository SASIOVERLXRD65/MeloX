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
