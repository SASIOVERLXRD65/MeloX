# C3 玻璃技术隔离评估

此处是可复现的技术笔记与自写示例，不进入应用工程，无二进制或新增生产依赖。测试使用 Linux .NET SDK 8.0.408、net8.0-windows10.0.22621.0、x64、Microsoft.WindowsAppSDK 1.7.250401001。仅做包检查和 C# 编译，不运行候选库的私有 ABI。包来源 https://api.nuget.org/v3/index.json 。

| 方案 | 许可与目标 | 本次结论 |
|---|---|---|
| [WinUI.LiquidGlass / WinUI.Composition.Hlsl](https://github.com/Millennium-Science-Technology-R-D-Inst/WinUI.Composition.Hlsl/tree/c579becbb7fb06330d598f9dde06fd7d50ea8b0c) 1.4.0 | 两个 nupkg LICENSE.txt 均 MIT © 2026 hoshiizumiya，含 win-x64。Hlsl 声明 WindowsAppSDK ≥1.6.0 | 直接 C# restore 返回 NU1202。LiquidGlass 仅提供 native 和 net10.0-windows10.0.26100。另有非公开 Composition ABI，作者说明不支持时关闭。即使另建原生工程也须隔离崩溃和系统版本风险，不加载进 MeloX。|
| [LiquidGlassWinUI](https://github.com/luckyelysia/LiquidGlassWinUI/tree/647fd60c3ded87dc2a7472f813ec86a265529509) | MIT © 2026 luckyelysia | README 要求 SDK 2.2.0、x64、IAT hook，排除。|
| [liquid-glass-WinUI](https://github.com/pratikone/liquid-glass-WinUI/tree/57d846163ceae7e893ac5aab39e9daa0128f8ed0) | 仓库树未见 LICENSE | 不复制代码或素材。|
| [Microsoft Win2D](https://github.com/microsoft/Win2D) | Microsoft.Graphics.Win2D 二进制包 nuspec 指向 [Microsoft EULA](http://www.microsoft.com/web/webpi/eula/eula_win2d_10012014.htm)，发布前单独核对再分发条款与 GPLv3 兼容性 | 1.4.0 依赖 Microsoft.WindowsAppSDK.WinUI 1.8.260204000。1.3.2 要求 WindowsAppSDK ≥1.6.241114003。1.3.2 隔离编译 GaussianBlurEffect 和 DisplacementMapEffect 组合通过，零警告。运行时效果工厂能否接受此效果图尚未验证。|

分别在两个空目录复制对应 .txt 并去掉末尾 .txt。不要在应用工程目录内还原。Metadata 项目只执行 dotnet restore，预期 NU1202。Probe 项目执行 dotnet restore 后 dotnet build --no-restore。实测使用本地 NuGet 包目录作为还原源，SDK 包已缓存。若在线还原先验证包哈希。包 SHA256 如下。

```
d5a079b4668d273aab0108a86a8791de55d745193839e8da0769da641c86ff9a  WinUI.Composition.Hlsl.1.4.0
4b257fb856ef11c596e3892a37c04014265d4e923361ffd0ec7ce863efc35641  WinUI.LiquidGlass.1.4.0
80557bf78a05f40831e97946f6624b02d8d1abf60b58ddb7c617113cf62ee0ad  Microsoft.Graphics.Win2D.1.3.2
e13866088b3c50205aae36e9e4cb3c23b21d11c4b4590ddcbeaafa9ea2c79f48  Microsoft.Graphics.Win2D.1.4.0
```

下一步按 [Visual Layer](https://github.com/MicrosoftDocs/windows-dev-docs/blob/docs/hub/apps/develop/composition/using-the-visual-layer-with-xaml.md) 和 [Composition Effects](https://github.com/MicrosoftDocs/windows-dev-docs/blob/docs/hub/apps/develop/composition/composition-effects.md) 在单独 Windows 宿主验证。只给自有内容和生成法线纹理，禁止屏幕捕获。若 Composition 工厂不支持位移，另测 D2D 离屏绘制到 CompositionDrawingSurface。需覆盖透明关闭、设备丢失、软件渲染及尺寸变化，默认回退公开 Acrylic 或不透明色。未确认许可和稳定性前不入包。
