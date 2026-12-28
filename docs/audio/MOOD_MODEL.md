# MeloX 本地音乐情绪模型

## 选型与许可记录

本分支使用 Google YAMNet 的真实预训练参数。没有训练新模型，没有下载训练录音。只在应用内执行本地推理。以下数据集和评测口径不同，数值不可直接排名。

| 候选 | 权重与数据 | 证据和端侧取舍 |
| --- | --- | --- |
| [Google YAMNet TFLite v1](https://www.kaggle.com/models/google/yamnet/tfLite/tflite/1) | [Google 在 Kaggle 的模型元数据](https://www.kaggle.com/api/v1/models/list?search=yamnet) 中 google/yamnet 的 tfLite/tflite 实例 630、版本 763、versionNumber 1、licenseName Apache 2.0。[实现](https://github.com/tensorflow/models/tree/2dd332f51fda25f291331af4dca125f5fb9674d6/research/audioset/yamnet)同为 Apache 2.0。 | 选用。原始模型 16,096,668 字节。MobileNet 卷积和固定大小输入适合 Core ML。[官方报告](https://github.com/tensorflow/models/blob/2dd332f51fda25f291331af4dca125f5fb9674d6/research/audioset/yamnet/README.md) 的 balanced mAP 为 0.306，涵盖 AudioSet 521 类，不能当成音乐情绪准确率。 |
| [MTG DEAM / MusiCNN](https://essentia.upf.edu/models/classification-heads/deam/deam-msd-musicnn-2.json) | [MTG 许可](https://essentia.upf.edu/models.html)要求 CC BY-NC-SA 4.0 或单独商业许可。训练集为 [DEAM](https://cvml.unige.ch/databases/DEAM/)。未取得额外授权。 | 元数据报告效价与唤醒度 CCC 为 0.778 和 0.647。约 82 KB 的分类头还需配套主干。未转换，未测延迟。 |
| [MERT 情绪 INT8](https://huggingface.co/huyleit/mert-v1-95m-music-emotion-int8) | 模型卡的下游声明不能替代[基础权重的 CC BY-NC 4.0](https://huggingface.co/m-a-p/MERT-v1-95M)。未确认全链路授权，未集成。 | 作者报告效价与唤醒度 CCC 为 0.7358 和 0.8204。约 96 MB 的 ONNX，24 kHz、15 秒输入超出现有 8 秒采集，未测转换和延迟。 |

[AudioSet 下载与许可](https://research.google.com/audioset/download.html)给出数据集 CC BY 4.0、分类体系 CC BY-SA 4.0。YouTube 原音频不随数据集授权。应用未复制语料、完整分类体系、原始标签表或第三方推理库。保留七个输出索引，中文展示名称为本地简写。原作者、修改说明、数据归属和 Apache 2.0 全文在 [MeloXMood-LICENSE.txt](../../MeloXShared/Playback/MeloXMood-LICENSE.txt)，两个应用的项目许可页均可查看。保留该资源及模型内元数据。不改变原项目及其他依赖的许可。转换工具仅供开发使用。

## 固定版本与复现

- [原始归档](https://www.kaggle.com/api/v1/models/google/yamnet/TfLite/tflite/1/download) 实测 SHA256 为 `be65f33dc14caf40e2044c71ebb2633d04deb059b6916eaa06a408e1070b018c`。解压后的 `1.tflite` 是实际转换输入，SHA256 为 `141fba1cdaae842c816f28edc4937e8b4f0af4c8df21862ccc6b52dc567993c3`。
- `MeloXShared/Playback/MeloXMoodNet.mlmodel` 为 12,814,041 字节，SHA256 为 `69025cfc59ff73924126ef18859eef967ffd9cadb894384facad184956a04198`。元数据版本和分数缓存版本为 `yamnet-v1-141fba1c-melox-1`。修改前处理、权重、输出顺序时同时递增版本，更新哈希和数值参考。
- 复现环境为 Python 3.12、NumPy 2.2.6、coremltools 9.0、protobuf 5.29.5、tflite 2.18.0、ai-edge-litert 1.4.0。常规构建直接使用仓库的模型，无需下载或安装 Python 模型依赖。

在仓库根目录使用独立 Python 环境。将上述已核验输入放入临时目录后执行以下命令。

```bash
export OPENBLAS_NUM_THREADS=1 PYTHONDONTWRITEBYTECODE=1
python3 Tools/Mood/convert.py /tmp/1.tflite /tmp/rebuilt.mlmodel
cmp /tmp/rebuilt.mlmodel MeloXShared/Playback/MeloXMoodNet.mlmodel
python3 Tools/Mood/verify.py /tmp/1.tflite MeloXShared/Playback/MeloXMoodNet.mlmodel
python3 Tools/Mood/benchmark.py /tmp/1.tflite
bash Tests/Audio/run.sh
```

`convert.py` 校验原始浮点文件，读取算子 84–110 的 27 层卷积，保留 SAME 右下补齐、深度分组、融合后的偏置、ReLU 和全局平均池化，转置权重到 Core ML 布局。只抽取全连接层对应的七行，保留独立 sigmoid。未量化、未重训。Xcode 在两个应用目标编译共享的模型。输入为 Float32 logMel [1,96,64]，输出为 Float32 scores [7]。按[官方表](https://github.com/tensorflow/models/blob/2dd332f51fda25f291331af4dca125f5fb9674d6/research/audioset/yamnet/yamnet_class_map.csv)依次为音乐 132、愉悦 271、悲伤 272、温柔 273、激昂 274、愤怒 275、惊悚 276。

## 预处理和解释边界

`MoodFrontend.swift` 只读现有 mx_samples 发布的完整 8 秒交错浮点缓存。左右声道取均值，限制到 ±1，在采集率不为 16 kHz 时用 192 抽头 Blackman 窗 sinc、256 相位插值至 16 kHz。首、中、末三个完整窗口起点 0、53760、107520，各 15600 个采样。每窗 96 帧，周期 Hann 400 点，步长 160，512 点 FFT 取幅度，125–7500 Hz 的 64 个 mel 三角滤波器，取 ln(能量和 + 0.001)，按时间优先展开。任一所选窗口过静、单声道相消或输入非法则放弃。Phase 2 上游分组平均形成的混叠无法完全消除。

`MusicMood.swift` 的 MoodEvidence 以音乐分数至少 0.6 的窗口计算六类均值。至少两窗有效，最高均值至少 0.015，与次高相对差至少 0.20，至少两窗该类胜出且分数不低于 0.01。综合证据为 0.45 × 同意窗口数/3 + 0.30 × 相对差 + 0.25 × min(1, 最高均值/0.05)，低于 0.60 则回退。独立分数未经概率校准，以上为保守工程门槛。界面不显示概率。六个类别按均值加权投影到效价和唤醒度，坐标用于调音，不能作为直接回归真值。模型没有平静、浪漫、紧张、梦幻、怀旧的独立分类能力，不把相邻词冒充目标类别，也不推断听者情绪。

## 本地验收与限制

Linux x86_64、AMD EPYC 9V74 虚拟机、2 CPU 配额。LiteRT CPU 单线程、XNNPACK、16 kHz 合成双音、一次预热后 20 次，每次三个窗口。一次记录的中位墙钟 19.04 ms、进程 CPU 16.62 ms、进程峰值 RSS 74,412 KiB，含 Python 和原始模型。共享机器上会波动。以下均未测 Apple 真机、Core ML 内存、温升或续航。

- `verify.py` 从磁盘重新解析 Core ML 图，用独立 NumPy 算子与原始 LiteRT 同一 log-mel 输入对照。双音、噪声、扫频、脉冲各三窗，七个输出最大绝对误差 9.48×10⁻⁷ 以下。16 kHz 双音另外用 NumPy 参考比较全部 18,432 个 Swift 输入值，最大绝对误差 2.39×10⁻⁷ 以下。Swift 测试保留关键点与多采样率检查。Apple 端还须实际完成 coremlcompiler 编译并用 MLModel 对照 LiteRT 参考。
- 以下四份独立公有领域录音只用于本地验证。无音频、谱图或个人数据进仓库。使用 FFmpeg 7.1.5 转 44.1 kHz 双声道 Float32。每 30 秒独立截取 8 秒，前三份长录音截至第 180 秒起点，短录音取 0、30、60、90 秒。各片段独立送入生产 Swift 采集和前处理，NumPy 解释打包的网络，回到生产决策与 C 渲染，默认 50% 强度，未附曲风和 BeatNet 提示。此为开发验证，应用仅采集每次加载的起始 8 秒。
- 原始文件 SHA256 在 `Tools/Mood/evaluate.py` 白名单中。令四个参数分别指向下表来源的本地 OGG 文件，运行 `python3 Tools/Mood/evaluate.py chopin.ogg joplin.ogg second.ogg fourth.ogg`。脚本只读取本地文件，在临时目录处理并清理。

| 来源与授权 | 片段数 | 接受的起点（秒） |
| --- | ---: | --- |
| [Luke Faulkner 演奏肖邦夜曲 Op.48 No.1，录音 CC0](https://commons.wikimedia.org/wiki/File:Chopin_Nocturne_in_C_minor_Op._48_no._1_Luke_Faulkner.ogg) | 7 | 温柔 60、150、180 |
| [美国海军陆战队军乐团 1906 年 Maple Leaf Rag，作品与录音公有领域](https://commons.wikimedia.org/wiki/File:1906_-_Scott_Joplin%27s_Maple_Leaf_Rag_%281899%29_played_by_the_United_States_Marine_Band.ogg) | 4 | 全部回退 |
| [Musopen Symphony Orchestra 柴可夫斯基第六交响曲第二乐章，乐曲 PDM、录音 CC0](https://commons.wikimedia.org/wiki/File:Tchaikovsky%2C_Symphony_No._6_in_B_minor%2C_Op._74%2C_%27Pathetique%27_-_II._Allegro_con_gracia.ogg) | 7 | 温柔 150 |
| [同一乐团第四乐章，乐曲 PDM、录音 CC0](https://commons.wikimedia.org/wiki/File:Tchaikovsky%2C_Symphony_No._6_in_B_minor%2C_Op._74%2C_%27Pathetique%27_-_IV._Finale_Adagio_lamentoso.ogg) | 7 | 悲伤 30、120、180 |

25 段中 7 段微调，平均绝对样本差在 0.0000824–0.0001502 之间，18 段与 Phase 2 逐样本相同。所有输出有限，最大采样峰值 0.497409。Swift 前处理中位 23.36 ms，NumPy 逐层解释三窗中位 1290 ms，解释进程峰值 RSS 249,608 KiB，包含反复解析权重开销。它不代表应用延迟。四首开头均回退，说明只取开头容易漏掉音乐主体。未用这些片段降低门槛。没有人工标注，无法计算准确率或宣称已验证全部类别。正式验收还需要更多合法、有标注的音乐和设备实测。
