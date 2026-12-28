# 桌面对照基准

已查看 README 引用的六张 Mac 图。下表只对照源码及 Mac 参考图。未取得 Windows 11 实机图，六页均未通过视觉验收。原图仅用作检查依据，不打入客户端。

|原图|可观察布局|Windows 差距及复测|
|---|---|---|
|[首页](https://melox.luoxe.cn/mac/home.png) 1960×1184|左侧独立暗色圆角栏、红色选中胶囊，右侧三张竖向推荐卡片，底部半透明条仅跨内容区|当前是本地队列与基础操作栏。按 DesktopSidebar.swift 初始宽 199、边距 8 校准；底部改为悬浮并让内容在其下滚动|
|[沉浸](https://melox.luoxe.cn/mac/immersive-player.png) 1960×1184|左半封面和播放控制、右半高亮歌词、右上音量，封面色铺满|当前 F11 仅切换窗口状态。需另做沉浸路由，验证切入中途反向、退出恢复最大化|
|[歌词侧栏](https://melox.luoxe.cn/mac/lyrics-pane.png) 2414×1356|歌词覆盖右侧约三成，底层卡片经模糊仍可见，非焦点行渐隐|当前独立列和字重变化。需改为可收起材质层，实现长音、间奏、弹簧及减动态版本|
|[播放队列](https://melox.luoxe.cn/mac/queue.png) 1960×1184|沉浸右栏顶部混音与续播，歌曲小封面及分隔线，下方清除入口|当前文件名列表。需接入真实播放策略和可重排队列后再复测跳歌|
|[歌单](https://melox.luoxe.cn/mac/playlist.png) 1960×1356|大封面、右侧标题与元数据、红色播放动作，下方曲目与时长列|缺详情路由。验证长标题截断、收藏星标、滚动吸顶和窄窗口|
|[账号](https://melox.luoxe.cn/mac/account.png) 1960×1184|主页压暗，居中圆角操作面板，底部确认|尚未接入账号。验证键盘焦点限制、Esc、关窗后的焦点恢复及登出存储清理|

基线尺寸另见 DesktopNowPlayingLayout.swift。分别在 100%、150%、200% DPI 和亮暗、高对比下记录客户区逻辑尺寸与物理像素。使用合成音频和自写歌词录制播放、暂停、拖动和快速反向操作，截取同一播放位置，不收集账号、通知或其他窗口。速度与帧间隔须读取实测数据。

## B2 首轮原生画面复核

实测平台为 Windows Server 2022 x64 的 WinUI 客户区，测试信号无内嵌封面，歌词为自写样本。与真实桌面 DWM、用户主题及音乐输出仍需分开验收。

- [211a293 初测](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52256597700) 的 232×77 紧凑客户区裁切展开按钮。1024×768 沉浸窗口短歌词靠上，浅色字面配透明底对比度不足。
- [70aad5b 复测画面](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52257191006/artifacts/18033403815) 的 260×75 紧凑视图可见完整四个图标与标题。沉浸视图 1024×768，当前行移至右侧中部，可见高亮字、翻译和罗马音。用户未提供本地封面，因此显示音符占位。
- 原生截图由 App/Smoke.cs 调用 RenderTargetBitmap 输出，可按 VERIFY_X64.md 复现。CI 工件保留两天。对比 Mac 参考仍缺封面驱动的动态背景、模糊焦点、精细控制器、长歌词持续居中与宽屏响应式细节。未测帧率和音画同步。

## C1 焦点画面

[WinUI 客户区截图](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52258507432/artifacts/18034916826) 中的 focus.png 已查看。右侧双语焦点位于歌词区上部约四分之一处，当前字着色，前后行可见。顶部一行在边界处直接截断，仍需渐隐遮罩。画面由测试代码向歌词组件传入固定时间，底栏保持未播放状态，不代表真机同步。

### C2 首页
对照 youshen2/MeloX 3ab37b7 的 DesktopRootView、DesktopHomeView / DesktopHomeQuickActionsView、DesktopSidebar、DesktopBottomPlayer / DesktopBottomPlayerMetrics、DesktopNowPlayingGlass 和小茗的官方预览。常规侧栏 199 DIP，精选卡 3:4，间距 20，窄窗缩小。内容区浮条上限 700 × 56，底距 10。WinUI AcrylicBrush 仅用于播放器，侧栏用透明填充，窗口 Mica 单独控制，不等同 Apple glassEffect。第三卡用原创行星，歌单用几何占位。RenderTargetBitmap 无法验收桌面合成折射与实际多屏 DPI。

Windows Server 2022 实际启动 34379ee，XAML RasterizationScale=1。home.png 1028×760，home-small.png、home-opaque.png、search.png 均为 824×612。对照官方图，三列比例、独立导航和浮条位置已接近；歌单标题在首屏受悬浮条遮挡，需滚动，窄窗更明显。关闭材质截图与开启仅细微变化，不能据此宣称实现 Mac 玻璃效果。搜索有入口与提示，仍有大量空白，分类选择器等次级控件尚需统一。未测 125/150/200%、实体 Win11、触控与动画帧时间。截图中部分占位和导航有缺字，搜索测试直接调用页面未触发导航高亮，后续源码修正待实拍。

### C3 材质和动效基准

对照 3ab37b7 的 DesktopHomeQuickActionsView（hover 1.012，easeOut 160 ms）、DesktopMainWindowConfiguration（面板 easeInOut 280 ms）、DesktopBottomProgressMetrics 与 DesktopBottomSeekBar（2/7，按下纵向 1.14）。Motion.cs 通过 Composition 缩放，反向使用 StartingValue，面板目前仅有进入淡显。侧栏按压幅度按 Windows 热区调校。未声称复刻弹簧和完整进出联动。

Glass.cs 仅对首页 ScrollViewer 采样，视图变化时合并请求，四分之一逻辑分辨率，后台对浮条范围加权模糊并对胶囊边缘做坐标偏移。原生 Acrylic 和渐变高光叠加。无桌面抓屏、无保存或上传采样、无持续帧循环。透明关时不采样，使用纯色。CPU 采样有延迟，不能当作实时 GPU 折射。后续评估 Composition shader 避免读回。

#### C3 Windows 实测

[52300721218](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52300721218)，Windows Server 2022，XAML RasterizationScale=1。6 张 RenderTargetBitmap 取样均来自 WinUI 窗口。普通 1028×760 首页被采在淡入途中，主区明显偏暗，不能作为稳态验收。824×612 深浅色三列均可见，歌单和本地音乐缺字消失，搜索选中条正确，有分类和 5 条自写歌单。搜索框提示偏暗。首屏仍需滚动才能看完歌单，未对比真实多 DPI 和实体显卡。

在同尺寸 home-small、home-opaque、home-scroll 取播放条内部 x=[382,597), y=[561,588)。逐像素求 RGB 各通道绝对差再取区域均值。透明开关 C2 为 0/0/0，C3 为 21.14/43.60/30.70。C3 滚动 105 DIP 前后为 22.01/38.82/27.75。颜色确实响应，色块分界仍明显，不证明物理折射或动态帧率。

动态检查日志 backdrop=True reversalBatch=True reducedTrack=3.99->1 scrollY=105 sampled=True。75 ms 时反向，Composition 批次发出完成事件，减少动态时直接检查缩放。未测真鼠标中断轨迹和帧间连续性，非录屏。下一步等待转场完成再拍稳态，逐帧验侧栏和歌词/队列进出，处理提示文字对比度与材质采样延迟。候选库见 [隔离评估](glass-probe/README.md)。

### C4 真实运行与限定结论

[Windows Server 2022 CI 52302627940](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52302627940) 在 3bcec9747c065092d496db1329b63b5e5868d8eb 运行。scale=1，普通窗口 1028×760，窄窗口 824×612。普通截图延后拍摄，C3 淡入中途偏暗问题没有重现。控制条仍有底层标题透字，普通窗口尤明显。下一步把图文高频成分先做可分离低通，再折射，并保护歌名和进度时间区域对比度。

- 主应用同一个 Lens 实例实际提交 D3D11 compute，硬件驱动创建成功且 DXGI 适配器无 SOFTWARE 标志。可能为虚拟适配器，未识别物理显卡。Win2D 隔离宿主的离屏条纹位移 4px 通过，ForceSoftwareRenderer=False 仅说明没有强制软件渲染。
- 440×54 自制棋盘分别输出 grid、bend、dispersion、final。中心采样未移动（允许 1 灰阶误差）。上下各 9 行共 7920 个像素含未裁切的角落，7560 个蓝通道变化超过 20，5032 个红蓝差超过 12。棋盘是着色器的矩形输出，应用再通过 XAML 圆角裁切。
- C3 同一区域计算 RGB 平均绝对差。C4 对比关闭折射约 8.31/7.55/8.66，对比关闭透明 23.00/36.83/23.08，滚动 105 DIP 后 23.92/33.14/22.28。存在可测变化，尚不代表 Mac 像素一致。
- 程序调用高光控制器检查按下、拖动、反向、忽略其他指针、取消复位。Composition 反向批次完成。未注入真实输入，仍待实体拖动、丢焦、触控、快速调整大小、设备丢失和多 DPI 性能验证。不是 GPU 全链路零拷贝，也未测 WARP 路径。

### C5 可读性与缓存实测

[Windows CI 52304163463](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52304163463)，Server 2022，scale=1。15 张来自客户端的截图及计算输出，未生成替代画面。

- C4 与 C5 普通窗 1028×760 的 home.png。控制条前景标题在 C5 加宽，避开标题、时间、轨道后取相同背景区域 [600,659) × [713,730)。用 Pillow convert('L') 计算亮度范围和总体标准差，C4 为 26–109、21.87，C5 为 28–40、2.86。这一区域原歌单文字已无法辨认，不能推断所有背景。浮条外左侧仍可能露出标题开头。
- 824×612 窄窗深浅色与不透明开关、滚动 105 DIP、搜索亮暗、浅色输入“清晨”选中歌单、回到普通窗口。搜索仅验证界面，未发在线查询。按 C3 的播放条采样框，C5 滚动前后平均绝对 RGB 差 15.60/23.16/15.47，开启与关闭透明差 15.16/25.49/16.25。回到普通窗前后全图各通道平均绝对差均小于 0.002。
- 窄窗缓冲实际 149688 字节，对应 C4 相同逻辑尺寸未降采样估算 1351840 字节，减少 88.93%。D3D11 输入 13968 字节。20 次逐次等待的静止刷新无额外读回，强制素材变化复用托管缓冲和位图。预热后 GlassFilter 的 32 次同步调用共 0 字节托管分配，单像素交替条纹差 255 降到 5，大区块差保持 255。此数字不覆盖 WinRT、帧调度、GPU 和整应用，未测实际帧率。
- D3D11 硬件驱动路径，合成全尺寸棋盘中心稳定，边缘移动 7560、色散 5032，反向动画、取消与减少动态检查通过。生产贴图降采样会牺牲微小折射细节。下一步在高 DPI 实测稳定性及拖动，评估基于 GPU 局部表面的直接采样。

### C6 沉浸播放与控制符号

[CI 52306293556](https://github.com/SASIOVERLXRD65/MeloX/actions/runs/52306293556) 测试 0297c1e。1024×768 全屏，封面宽 308，焦点图中封面中心约 (256,316)，主歌词位于右栏。远行目前降采样后放大，边缘仍有像素颗粒。48 行跳转前进误差 0.5 DIP，手动浏览保持 82.2 DIP，回跳约 0。歌词、队列、歌词、队列交错切换后检查命中与返回，音量设置 0.61 再回 0.25。原创图与 PNG 解码分别渲染两个胶囊，硬件路径计数 4，静止复用。截图含两种底栏符号、聚焦/短句、队列、返回和 260×199 迷你视图。迷你背景目前未铺满。无实体音频、真实触屏、高 DPI 或视频流畅度验证。

### C7 初次内容页检查

33a4d85 的 Windows 运行 52354262751，查看 home、home-small、discovery、library 原生截图。首页双卡、发现四列已呈现。测试无账号，用自写数据和几何占位。收藏页两个行内操作过密，调整至更多菜单。筛选即时断言失败，改为同步 TextChanging，截图后核对唯一曲目 ID、清空及移除。此构建未交付。

231a7e3 的 Windows 运行 52355771046 通过。检查 library-search 显示“晨间”仅余一行，已去掉行内重复操作。login-options 824×612 三入口可见。focus、stage-queue 为 1024×768，使用原创图和自写文本，焦点偏移 0.9 → 82.6 → 0 DIP。卸载及跨版本 C6 更新已通过。更新向导内部仍绘制旧图形，改为嵌入 Desktop PNG。机器音频端点为 0，未证明可听播放。
