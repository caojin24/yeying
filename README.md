# 夜莺 · 本地会议录音与转写工具

夜莺是一款 Windows 桌面会议记录工具：同时录制**麦克风**和**电脑声音**两路音频，在本地完成语音识别与说话人区分，生成带时间戳的逐字稿，并可选调用本机 Claude Code CLI 生成中文会议总结。录音和转写全部在本机进行，不需要联网；只有点击"发送并生成"总结时才会把逐字稿交给 Claude CLI。

界面预览：

| 录音小窗 | 主窗口 · 逐字稿 |
|---|---|
| ![小窗](夜莺小窗.png) | ![主窗口](夜莺主窗口.png) |

| Claude 总结 | 总结提示词 |
|---|---|
| ![Claude 总结](Claude总结.png) | ![总结提示词](总结提示词.png) |

## 功能

- **双路录音**：WASAPI 采麦克风 + WASAPI Loopback 采电脑播放的所有声音；每 30 分钟自动分段（`.partNNNNNN.wav`），暂停不计时，无固定时长上限。
- **本地转写**：基于 [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)
  - [SenseVoice Small INT8](https://github.com/FunAudioLLM/SenseVoice) 多语种识别
  - [3D-Speaker ERes2Net](https://github.com/modelscope/3D-Speaker) 声纹提取，自行实现说话人聚类（`Worker.cs` 中的 `SpeakerTracker`）
  - 自适应 RMS 能量 VAD + 音高周期性过滤敲击/杂音；两路分别识别后按时间合并
- **后台持续转写**：录音期间常驻低优先级转写进程，每 15 秒滚动增量识别并缓存到 `转写缓存/`，保持整场连续的发言人编号；停止录音后通常 1～2 秒即可查看逐字稿。
- **无损归档**：两路原轨 + 48 kHz 单声道完整混音，自动编码 FLAC（[FLAC 1.4.3](https://xiph.org/flac/)）。
- **逐字稿编辑与回听**：主窗口内直接修改段落、添加/筛选星标、按时间戳回放到任意句；修改自动保存。
- **Claude 会议总结（可选）**：调用本机 `claude` CLI 生成会议要点、决策、行动项、风险与分歧、待确认问题，支持"全部发言 / 仅星标"、自定义关注点与总结提示词、长文本分批归纳再合并；结果保存为 `会议总结.md`。
- **导出**：一键导出录音、两路原轨、逐字稿（DOCX / TXT / Markdown）和最新总结到 `导出/` 目录。
- **安全删除**：整场录音移入 Windows 回收站，不做永久删除。

## 目录结构

```
src/                  全部源码（C#，无解决方案文件）
  App.cs              托盘、小窗、全局热键、设备设置
  Capture.cs          WASAPI 双路采集
  Parts.cs            30 分钟分段 WAV 的写入与跨段读取
  Actions.cs          录音流程、后台转写进程管理
  Worker.cs           转写/混音/FLAC 编码（编译为 处理器.exe）
  Library.cs/.xaml    主窗口：录音库、逐字稿、回放
  Summary.cs/.xaml    Claude 总结窗口
  Claude.cs           Claude CLI 调用与分批总结
  Export.cs           导出（TXT/Markdown/DOCX）
  Recycle.cs          移入回收站
  Pop.xaml, Bird.xaml 界面与图标资源
  bird.ico            程序图标
  Smoke.cs 等          单独编译的验证脚本（不在构建脚本内）
构建.ps1              使用 .NET Framework 4 自带 csc.exe 编译两个 exe
yeying/               运行目录（模型、DLL、FLAC 编码器、许可、说明已入库；exe 由 构建.ps1 生成；录音库不入库）
夜莺-便携版.zip        打包好的可运行便携包（未入库）
deps/                 开发临时产物：依赖包、模型下载、测试输出（未入库）
```

## 克隆之后的处理步骤

仓库已通过 **Git LFS** 托管识别模型和运行库（约 295 MB），clone 下来后按下面步骤即可运行。

### 1. 安装 Git 和 Git LFS

Windows 上安装 [Git for Windows](https://git-scm.com/download/win)（自带 `git-lfs`），或：

```powershell
winget install --id Git.Git -e --source winget
```

新开一个终端确认两者可用：

```powershell
git --version
git lfs version
```

### 2. 克隆仓库

```powershell
git lfs install          # 每台电脑执行一次，安装 Git LFS 钩子
git clone https://github.com/caojin24/yeying.git
cd yeying
```

克隆过程中会自动下载 `yeying/models/` 下的模型和 `yeying/*.dll`。`yeying/录音库/`（个人录音）不在仓库中，首次运行时会自动创建。

### 3. 确认模型已完整下载

```powershell
Get-ChildItem yeying\models | Select-Object Name, Length
```

正常大小：`model.int8.onnx` 约 228 MB、`embed.onnx` 约 38 MB、`model.onnx` 约 5.7 MB、`tokens.txt` 约 0.3 MB。如果是克隆时没装 LFS，这些文件只有几百字节（指针文件），补装后执行：

```powershell
git lfs install
git lfs pull
```

### 4. 编译

需要 Windows x64 和 .NET Framework 4（`csc.exe` 随 Windows 自带，无需安装 Visual Studio）：

```powershell
powershell -ExecutionPolicy Bypass -File .\构建.ps1
```

生成 `yeying\夜莺.exe`（主程序）和 `yeying\处理器.exe`（转写后端）。如果提示脚本被禁止运行，用上面的 `-ExecutionPolicy Bypass` 方式即可。

### 5. 运行

```powershell
.\yeying\夜莺.exe
```

首次运行建议：

1. 单击托盘鸟图标打开小窗，点齿轮进入"设置"，选择麦克风和电脑声音设备；
2. 试录十几秒并回听，确认两路音量条都有变化；
3. 点"开始录音"→"结束录音"，等待转写完成，点"打开主窗口"查看逐字稿；
4. 如需 Claude 总结：安装并登录 Claude Code（`claude auth status` 检查），便携版不含 CLI。

详细操作见 [`yeying/使用说明.txt`](yeying/使用说明.txt)。

### 常见问题

- **`yeying/models` 里文件只有几百字节**：没走 LFS，执行 `git lfs install && git lfs pull`。
- **`git: command not found`**：Git 未安装或终端是在安装前打开的，重开终端再试。
- **`夜莺.exe` 被 SmartScreen 拦截**：选择"更多信息 → 仍要运行"（自编译程序无签名）。
- **无法识别人声 / 提示没有模型**：确认在 `yeying\` 目录下运行且 `models\` 完整；查看 `yeying\录音库\<会议>\error.log` 或 `后台转写.log`。
- **LFS 流量受限**：GitHub 免费账户 LFS 流量为每月 1 GB，约够完整克隆 3 次。可稍后重试，或按下方表格从官方发布页手动下载模型放入 `yeying\models\`。

## 运行环境与模型（Git LFS）

`yeying\` 中随仓库提供的文件：

| 文件 | 说明 |
|---|---|
| `models/model.int8.onnx` | SenseVoice Small INT8 识别模型（约 228 MB，来自 `sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17`） |
| `models/tokens.txt` | SenseVoice 词表 |
| `models/embed.onnx` | 3D-Speaker ERes2Net 声纹模型（约 38 MB） |
| `models/model.onnx` | pyannote segmentation 3.0 分段模型（约 5.7 MB，随包附带，当前代码未加载） |
| `NAudio.dll` | [NAudio](https://github.com/naudio/NAudio) 1.10.0 |
| `sherpa-onnx.dll`、`sherpa-onnx-c-api.dll`、`onnxruntime.dll` | sherpa-onnx 1.13.8 及其 ONNX Runtime 依赖 |
| `flac.exe`、`libFLAC.dll` | FLAC 1.4.3 编码器 |
| `夜莺.exe`、`处理器.exe` | 运行 `构建.ps1` 生成（未入库） |

`yeying\许可\` 中保留了各第三方组件的许可原文。模型文件较大（合计约 272 MB），依赖 GitHub 的 LFS 免费额度；如果克隆时下载受限，可按上表文件名从各自的官方发布页获取并放入 `yeying\models\`。

## 使用要点

1. 将 `yeying\` 整个文件夹放在有写入权限、空间充足的本地磁盘，双击 `夜莺.exe`。
2. 单击托盘鸟图标打开小窗；右键托盘可打开主窗口或退出。全局热键 `Ctrl+Alt+R` 开始/结束录音，`Ctrl+Alt+P` 暂停/继续（被占用时不生效）。
3. 在"设置"中选好麦克风和电脑声音设备，先试录十几秒回听；录音前请告知参会人并征得同意。
4. 录音中按"标记重点"会记录时间点，打开该场逐字稿时对应段落自动加星。
5. 主窗口左上角"录音库"切换历史录音；右上角"…"可打开录音文件夹、重新转写或删除录音。
6. 点击"Claude 总结"→"发送并生成"才会调用 Claude CLI。需要本机已安装并登录 Claude Code（`claude auth status` 可检查），便携包不含 CLI。

磁盘占用参考：双路原轨 + 混音 + FLAC，建议每小时预留至少 5 GB 空间。

## 单场录音目录格式

`yeying\录音库\<yyyy-MM-dd HH时mm分ss秒>\`：

- `本地.wav` / `远程.wav`（超过 30 分钟后接 `.part000002.wav` …）
- `完整录音.wav` / `完整录音.flac`、`本地.flac`、`远程.flac`
- `逐字稿.txt`（`[时:分:秒]  本地 · 发言人 N` + 正文）、`逐字稿.txt.原稿`、`逐字稿备份-*.txt`
- `会议总结.md`、`会议总结备份-*.md`
- `星标.txt`、`录音标记.txt`、`progress`、`转写缓存/`（转写完成后清理）
- 上级目录 `devices` 保存已选音频设备 ID

## 致谢与许可

- [NAudio](https://github.com/naudio/NAudio) 1.10.0
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 1.13.8 / ONNX Runtime
- [SenseVoice](https://github.com/FunAudioLLM/SenseVoice)
- [3D-Speaker](https://github.com/modelscope/3D-Speaker)
- [pyannote segmentation 3.0](https://github.com/pyannote/pyannote-audio)
- [FLAC](https://downloads.xiph.org/releases/flac/flac-1.4.3.tar.xz) 1.4.3

各第三方组件的许可文本见 `yeying\许可\` 目录。
