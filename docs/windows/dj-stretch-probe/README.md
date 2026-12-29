# 保调变速可行性试验

独立于安装包和播放入口。只在临时目录用上游头文件编译，不含上游媒体、代码副本、DLL 或用户数据。复现时将 probe.cpp 和 check.py 放进空目录，按下表取所列文件并保留两份 LICENSE.txt。无须下载整仓库。

|上游|固定提交与许可|临时目录文件|
|---|---|---|
|[Signalsmith Stretch 1.3.2](https://github.com/Signalsmith-Audio/signalsmith-stretch/tree/88061fd4eda56a2353c5d65c74aa3f4ccf76f9da)|88061fd4eda56a2353c5d65c74aa3f4ccf76f9da · MIT © 2022 Geraint Luff / Signalsmith Audio Ltd.|signalsmith-stretch.h、LICENSE.txt|
|[Signalsmith Linear 0.6.6](https://github.com/Signalsmith-Audio/linear/tree/7bb1c8f36794d6980080ce817c91f8da8fe56a66)|7bb1c8f36794d6980080ce817c91f8da8fe56a66 · MIT © 2025 Signalsmith Audio|将 fft.h、stft.h、LICENSE.txt 放入 signalsmith-linear/|

Stretch 的 CMakeLists.txt 指定 Linear 0.6.6。两份许可要求随实质性复制或分发保留版权及许可全文。对照上游 README 的 Latency / Seeking and starting，输入预读 inputLatency，尾部补等量静音，末端 flush 并裁去 outputLatency。只使用原速采样率，改变输入输出帧数比。Linux x64 实测命令如下。

```sh
g++ -std=c++17 -O2 -shared -fPIC probe.cpp -o probe.so
python3 check.py ./probe.so
```

|采样率|目标速度|输入帧|输出帧|输入与输出延迟各自帧数|中段实测 Hz|
|---|---|---|---|---|---|
|44100|0.96|132300|137812|2646|440.000|
|44100|1.04|132300|127212|2646|440.000|
|48000|0.96|144000|150000|2880|440.000|
|48000|1.04|144000|138462|2880|440.000|

合成单声道 440 Hz 正弦，仅检测有限输出、幅度和中段平均基频；不证明瞬态相位、音色、立体声一致性或 Windows 实时性。下阶段先验证 MSVC x64 和 .NET P/Invoke，双声道脉冲延迟、变速包络、取消与内存上限；再将有界窗口预渲染到备用 PCM，按 MixPlanner.Content/Progress 双向映射变速前后歌词、seek、标题和唱盘坐标。不得在音频回调中执行本原型的分配。失败必须保留原速路径。另见 DJ_RECOMMENDATIONS.md 中的 HOW 2 DJ 评分参考。它与变速库用途不同。
