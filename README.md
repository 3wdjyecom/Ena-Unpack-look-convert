# Ena ULC

按参考图制作的 WPF 小工具，支持 KiriKiri（KRKR）引擎的素材处理：

- **TLG → PNG**：立绘直接转成带透明通道的 PNG。
- **PIMG → TLG / 图片**：解析 PSB/PIMG 分层图，列出其中包含的 TLG 图层，可逐层预览并导出。
- **CG 差分浏览**：读取 PIMG 对应的 `cglist.csv`，把完整底图与差分图层合成后提供手动浏览。  
  （PIMG 的 CG 差入口已打开；MTN 差分和勾选差分播放按钮暂时隐藏。）
- **BGM 真实名称匹配**：读取提取出的 `soundlist_cn.csv` / `soundlist_tw.csv` / `soundlist.csv`，把 `bgm01.ogg` 等内部文件名显示为真实曲名。
- **存档解析**：内置 Kirikiri 存档还原，读取 `FE FE` 模式 0/1/2 的 `.asd`、`.ksd`、`.sav` 等文件，在预览区查看还原内容。
- **PNG 图片预览**：直接查看抓取出的 PNG。
- **文本 / 代码预览**：`.tjs`、`.sli`、`.csv`、`.txt`、`.ks`、`.json` 等脚本侧文件可在预览区只读查看；编译后的 TJS 字节码会显示可读字符串和十六进制预览。
- **AMV / WMV、MP4 视频 / OGG、Opus、MP3、WAV 音频预览**：可在预览区内播放、暂停、拖动进度条；视频支持全屏。播放时只有当前进度（如 `00:03 / 00:56` 中前面的冒号）会以 1 秒为周期消失/出现，总时长冒号保持静止；暂停后停止。
- **KiriKiri AMV（AJPM / AlphaMovie）**：内置 C# 解码器，打开 `.amv` 后解码为缓存 MP4，再使用现有视频预览区播放；首次打开需要等待解码和 FFmpeg 编码。
- **MTN / SD 图片预览与导出**：从 `.mtn`（PSB Motion）中读取全部 `source` 源贴图，在预览区浏览并导出为 PNG。
- **勾选批量导出**：文件前可勾选，支持全选和批量转换导出。
- **一键整理立绘**：递归扫描输出目录（分类子目录也算），按 `.stand` 识别同一人物，把 TLG、sinfo、psd、stand 归入 `立绘整理\人物名`；重复执行安全。
- **游戏内存抓取**：选择游戏 EXE 后通过 KrkrDump 启动（等同拖入 Loader），检测 KrkrDump 进程状态，显示游戏进程及 CPU/内存占用。
- **功能区导航**：顶部提供 **提取 / 存档解析 / 设置** 三个功能区。
- **设置**：可修改 KrkrDump 抓取输出目录，并同步写回 `KrkrDump.json`；也可手动指定 KrkrDump、FFmpeg、PsbDecompile 路径，以及开关任务栏标题滚动。
- **格式原理文档**：[原理解析.md](原理解析.md) 记录 TLG、PIMG、MTN、AMV、.ks.scn 的解析过程。
- **任务栏标题滚动**：标题过长时，任务栏标题会以跑马灯方式循环显示完整标题；顶部使用原生标题栏保持静止。可在设置中关闭。  
  Windows 原生标题栏和任务栏共用同一个标题，因此滚动仅在窗口非激活/最小化、任务栏标题可见时启用；窗口激活时恢复静止标题。

播放模块使用现成库，不依赖 ffmpeg：

- WMV：WPF `MediaElement`（Windows Media Foundation）
- OGG / Opus：`Concentus.Oggfile` 托管解码，NAudio `WaveOutEvent` 播放
- `FFmpeg` 只用于导出/格式转换

## 界面预览

功能区与提取界面：

![功能区](docs/功能区.png)

设置界面：

![设置界面](docs/设置界面.png)

TLG 模式：

![TLG 界面预览](docs/界面预览.png)

PIMG 模式：

![PIMG 界面预览](docs/PIMG界面预览.png)

视频预览：

![视频预览](docs/视频预览.png)

音频预览：

![音频预览](docs/音频预览.png)

抓取文件筛选与搜索：

![文件筛选与搜索](docs/文件筛选与搜索.png)

剧本预览：

![剧本预览](docs/剧本预览.png)

完成提示：

![通知提示](docs/通知提示.png)

## 使用方式

双击 `发布\Ena ULC.exe`。

### TLG / PIMG / PNG

1. 点击 **打开文件**，或把文件拖入预览区。
2. TLG/PIMG 会按原有流程解析；PNG 直接显示。
3. 在右上角 **转换为** 下拉框选择导出格式。
4. 点击 **确定**，选择保存位置并导出。

支持格式：

| 素材类型 | 可导出格式 |
| --- | --- |
| TLG | PNG、JPG、BMP、WEBP |
| PNG | PNG、JPG、BMP、WEBP |
| PIMG 图层 | TLG（原样提取）、PNG、JPG、BMP、WEBP |
| WMV / MP4 视频 | MP4、MKV、AVI、GIF |
| OGG / Opus / MP3 / WAV 音频 | MP3、WAV、FLAC、OGG |

PNG 会保留透明通道；JPG 会铺白底；WEBP 与视频/音频转换依赖 `FFmpeg\ffmpeg.exe`。

使用 ffmpeg 导出视频/音频时，界面底部会显示实时百分比进度；WebP 导出显示转换中状态。

### WMV / MP4 / OGG / Opus / MP3 预览

- 点击 **打开文件** 选择视频或音频，也可以从左侧抓取文件列表双击打开。
- 视频显示在预览区，音频显示音频卡片。
- 底部控制栏支持：
  - 播放 / 暂停
  - 拖动进度条跳转
  - 显示当前时间和总时长
- 视频支持：
  - 点击 **全屏** 按钮进入全屏
  - 双击视频进入全屏
  - 全屏中点击 **退出全屏 (Esc)** 或按 Escape 返回
  - 全屏底部保留播放/暂停、进度和退出控制
  - 进入/退出全屏会保持当前播放位置
- 键盘操作：
  - **空格**：播放 / 暂停（全屏和窗口内均支持）
  - **Esc**：退出全屏
- 进度条支持直接点击轨道跳转，也支持拖动。
- 视频解码：WMV / MP4 使用 WPF MediaElement（Windows Media Foundation）。
- 音频解码：
  - OGG / Opus：`Concentus.Oggfile` 按包流式解码，边解码边通过 NAudio 播放，不再预生成整段 WAV
  - MP3：NAudio `Mp3FileReader` 解码
  - WAV：NAudio `AudioFileReader`
  - 播放统一使用 `WaveOutEvent`，不调用 ffmpeg。

### MTN / SD 图片预览、动画与导出

1. 通过 **打开文件** 选择 `.mtn`，或双击抓取列表中的 `.mtn` 文件。
2. 工具解析 PSB Motion 的 `source` 资源，在右侧预览区显示图片，并在下方列出全部 SD 源图。
3. 点击下方列表中的图片即可切换预览，不会立即导出。
4. 在 **转换为** 中选择 PNG/JPG/BMP/WEBP 后点击 **确定**，可导出当前预览图片。
5. 点击 **全部导出** 可选择目录，按 `source` 原有结构批量导出全部图片，例如 `logo/icon/icon1.png`。
6. MTN 面板中的动作下拉框会列出 `object.<角色>.motion` 中的动作；默认优先选择带完整背景/身体的角色差分动作。
7. 点击 **动画渲染**，直接在右侧预览区播放，不另开窗口；默认关闭循环，完整播放一遍后停在最后一帧。
8. 支持完整层级、源图原点、裁剪、关键帧保持/三次贝塞尔插值、嵌套动作、首段与循环段；时间单位为 60 fps，可选 60/30 fps 显示和导出。局部效果保留透明度，不猜测叠加底图。
9. **← / ↑ / PageUp** 上一个动作，**→ / ↓ / PageDown** 下一个动作；到列表两端停止，不自动绕回。**Shift+←/→** 暂停并逐帧，**空格**暂停/继续，**Esc**暂停或取消导出。预览区有上一张/下一张按钮。切到「图片」后同样用方向键切换源图。
10. 预览区下方展开 **导出设置与动作巡览**，保留 **导出当前 PNG**（透明）和 **导出动画 MP4**（透明区域黑色），支持一遍、首段一次加三次循环或指定时长。巡览按动作列表原序播放，不是游戏剧情顺序；默认关闭。切换文件/源图时停止播放、取消进行中的导出并释放渲染器。
11. 样本 `sd001.mtn` 的画布为 1500×900，29 个动作，其中包括独立效果及遗留引用。文件不包含录像中所有动作的全局切换时间表，因此不会假称能自动复原整段游戏演出。遇到缺失引用、网格或自定义层序会提示能力限制。

**控制文件**

- `envinit.tjs` 中的 `motions` 表定义 `sd603a` 等素材到 `SD603.mtn` / 动作名的映射。
- `cglist.csv` 的 `thum_SD603` 行列出 `SD603A` 到 `SD603M` 的完整 CG 差分动作。
- `.mtn` 本身是 PSB Motion 文件，内部 `object.<角色>.motion.<动作>` 的 `layer` 与 `frameList` 控制图层拼接、坐标、缩放、透明度、遮罩和帧时间。
- 动画通过 `MtnAnimationRenderer` 在 WPF 中直接解析绘制，不依赖游戏 DLL、FreeMote 或旧外部渲染器；只有 MP4 编码需要 FFmpeg。
- 当前实现覆盖本次 SD001 样本所需的二维动画；不是完整 E-mote 引擎，网格、粒子、脚本事件、复杂自定义层序尚未实现。

### CG 差分 / MTN 图片序列播放

- 使用抓取列表的搜索、分类和文件夹筛选找到 CG 差分图片。
- 勾选多张图片（或 `.mtn`）后点击 **差分播放**。
- 图片会按文件名顺序播放；选中的 `.mtn` 会展开为全部 SD 源图。
- 播放窗口支持空格暂停、上一张/下一张、循环和播放间隔切换。

### PIMG 转 TLG

1. 打开 `.pimg` 文件。
2. 预览区下方显示 PIMG 内容列表。
3. 点击图层预览；在 **转换为** 中选择 `TLG` 时 **确定** 会原样提取选中图层；选择 PNG/JPG/BMP/WEBP 时会导出当前预览图。
4. **全部导出** 仍然批量提取原始 TLG。
5. 点击 **CG差分** 会：
   - 根据 PIMG 文件名匹配 `cglist.csv` 中的 `thum_EV...` 行
   - 选择完整底图（通常是 `BC` 图层）
   - 把每个差分图层叠加到底图上，合成为完整 CG
   - 打开一个左侧差分列表、右侧预览的窗口
   - 点击列表中的某一张才会切换，**不会自动播放**
   - 支持 ←/→ 切图，Esc 关闭

CG 差分完整合成效果：

![CG 差分](docs/CG差分.png)

### .ks.scn 剧本预览

1. 通过 **打开文件** 选择 `.ks.scn`，或在抓取文件列表中点击该文件。
2. 工具调用 `textout\PsbDecompile.exe` 反编译剧本。
3. 读取生成 JSON 中 `scenes[].texts` 的对话。
4. 右侧预览区顶部提供 **语言** 下拉框：
   - 默认 **自动检测**
   - 优先按 `languages` 的声明顺序识别中文：`tw` 在前时选繁体，`cn` 在前时选简体
   - 没有语言标记时，按文本中的简体字/繁体字/假名比例自动判断
   - 批量导出前还会用下拉框和一句对话预览确认语言
   - 可手动切换简体中文、繁体中文、原文或其他语言
5. 切换语言会立即重建预览和导出文本。
6. 预览区顶部还有 **对话 / 代码** 切换：
   - **对话**：显示提取后的剧本对话
   - **代码**：显示 PsbDecompile 生成的完整反编译 JSON，可滚动查看和复制
7. 在 **转换为** 中选择 `TXT` 后点击 **确定**，可以导出当前语言的对话。

反编译产生的临时 JSON 会在读取完成后自动删除。`textout` 文件夹的查找顺序与 `krkrdump`、`FFmpeg` 相同。

### `.tjs` / `.sli` / `.csv` 文本预览

1. 在抓取文件列表单击或双击这些文件，或通过 **打开文件** 选择。
2. 预览区显示只读文本视图：
   - `.sli`：WaveLoopManager 生成的循环点信息
   - `.csv`：自动识别 UTF-8 / UTF-16（含无 BOM 的 UTF-16LE），显示原始表格文本
   - `.tjs`：普通文本源码直接显示；`TJS2100` 编译字节码显示可读字符串和十六进制预览
3. 这些文件在批量导出时按原文件复制，不会被错误跳过。

### 存档解析

1. 点击顶部 **存档解析**。
2. 点击右上角 **打开存档文件**。
3. 选择 `.asd`、`.ksd`、`.sav`、`.dat`、`.txt` 或其他存档文件。
4. 工具会自动判断：
   - `FE FE 00 FF FE`：模式 0（逐字节异或）
   - `FE FE 01 FF FE`：模式 1（位交换）
   - `FE FE 02 FF FE`：模式 2（Deflate 压缩）
   - 普通 UTF-16 / UTF-8 文本
   - 无法识别时显示十六进制预览
5. 如果文件中包含 `bookMarkIndex` 存档点：
   - 右侧列表按 **快速存档 / 普通存档** 两组排列
   - 每个存档点显示截图、章节、时间和存档语句摘要
   - 存档截图支持 `.jpg`、`.jpeg`、`.bmp`、`.png`、`.webp`
   - 点击右侧存档点，左侧显示详细信息（不带图片）
   - 点击 **原始文本** 可切回完整还原文本
6. 没有存档点时显示还原后的完整文本，并在左侧显示文件名、路径、大小、格式、编码和行数。

该功能参考 MIT 协议的 **KirikiriTools / KirikiriDescrambler** 实现，版权与许可文本见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。

> `datasu` 的全进度写入功能暂时从 UI 中隐藏。

### KiriKiri AMV 视频

1. 通过 **打开文件** 选择 `.amv`，或在抓取文件列表中双击 AMV 文件。
2. 工具内置 C# 解码器解析 AJPM 容器、JPEG DCT 帧和 alpha 平面。
3. 首次打开会通过 FFmpeg 把帧序列缓存为 MP4，之后再次打开同一文件会直接复用缓存。
4. 解码完成后在现有视频预览区播放，支持播放/暂停、进度拖动、全屏。

AMV 的 alpha 信息在 MP4 预览中不会保留，预览画面按普通视频显示。

### BGM 真实名称

- 工具会自动在抓取目录、音频文件所在目录和游戏目录查找：
  1. `soundlist_cn.csv`
  2. `soundlist_tw.csv`
  3. `soundlist.csv`
- 对 `bgm01.ogg`、`BGM22.opus` 等内部文件名按大小写不敏感匹配真实曲名。
- 支持 soundlist 中的变体后缀：例如 `BGM51v` 可以匹配文件 `bgm51.opus`。
- 文件列表会显示：`真实曲名  ·  bgm01.ogg`。
- 音频预览卡片和标题显示真实曲名。
- 播放音频时，预览卡片上有 **挂载 soundlist...** 按钮，可以手动选择任意 `soundlist.csv` / `soundlist_cn.csv` 文件；挂载后立即刷新当前音频和文件列表。
- 手动挂载的列表优先于自动查找，直到关闭程序。
- 批量导出音频时优先使用真实曲名作为输出文件名。
- 搜索也支持搜索真实曲名。
- 已实测 `bgm51.opus` 通过 `soundlist_cn.csv` 显示为「恋爱吧少女！ (ShortVer.)」。

### 勾选批量导出

1. 在文件列表中勾选需要导出的文件，可以跨分类、跨文件夹勾选。
2. 勾选 **全选** 可选中当前筛选结果中的全部文件。
3. 点击 **批量导出** 后，先弹出 **每种文件的格式选择**：
   - 图片 / PIMG / MTN：保留原格式、PNG、JPG、BMP、WEBP
   - 视频：保留原格式、MP4、MKV、AVI、GIF
   - 音频：保留原格式、MP3、WAV、FLAC、OGG
   - 剧本：TXT（提取文本）或保留原格式 `.ks.scn`
   - 每种类型可以单独选择，也可以保留原格式
4. 如果剧本选择 TXT，并且勾选中包含 `.ks.scn`，会继续弹出 **语言选择** 窗口：
   - 下拉框列出检测到的语言（含自动检测）
   - 下方显示来自第一个勾选剧本的一句对话预览
   - 选择后该语言会应用到本次批量导出的所有剧本
5. 选择输出目录。
6. 批量转换开始后，点击顶部 **查看任务列表** 进入独立的任务页面：
   - 记录每个待转换文件
   - 显示每个文件的状态和进度条
   - 选中任务后可用 **上移 / 下移** 调整处理优先级
   - 正在转换的任务不能移动，后续任务会按新顺序执行
   - 点击 **返回提取** 回到文件浏览页
7. 按照每种类型选择的格式导出；保留原格式时会直接复制原文件（音频仍会按 soundlist 匹配真实名称）。
8. 底部进度条显示整体进度，完成后打开输出目录。

### 一键整理立绘

1. 点击左侧 **一键整理立绘**。
2. 工具**递归扫描整个抓取目录**（含 `其他\`、`TLG（立绘）\` 等子目录），以 `.stand` 文件名为人物名，识别同一人物的 TLG、`.sinfo`、`.psd`、`.stand` 文件。已经归类、已经整理过的情况都能直接再跑。
3. 在抓取目录下创建 `立绘整理\人物名\`，把对应文件移动进去。
4. 文件列表支持 **文件夹** 筛选，可进入 `立绘整理\人物名` 查看其中的 TLG 并双击预览。

### 游戏内存抓取

1. 确认 `krkrdump` 文件夹中存在 `KrkrDumpLoader.exe`、`KrkrDump.dll`、`KrkrDump.json`。
2. 点击左侧 **选择游戏 EXE**。
3. 工具通过 Windows Shell 调用 `KrkrDumpLoader.exe` 并传入游戏路径，效果等同把游戏 EXE 拖到 Loader 上。
4. 工具每秒检测 `KrkrDumpLoader` / `KrkrDump` 进程：存在时显示绿色“● KrkrDump 已启动”。
5. 同时查找所选游戏进程，显示进程名/PID、CPU 占用率和内存占用，并每秒刷新。
6. 读取 `KrkrDump.json` 的 `outputDirectory`，在右侧按类别显示并实时刷新文件。
7. 抓取文件区支持分类下拉筛选和搜索：
   - 分类：**全部 / 图片 / 视频 / 音乐 / 语音（.opus）/ 脚本 / TLG（立绘）/ PIMG（CG）/ .ks.scn（剧本）/ .mtn SD图 / 其他**
   - 音频分类规则：能在 `soundlist*.csv` 中匹配到曲名的归为 **音乐**，匹配不到的归为 **语音（.opus）**；没有 soundlist 时全部归为 **音乐**
   - `.ks.scn` 作为完整后缀识别，不会拆成 `.ks` 和 `.scn`
   - 搜索框按文件名或相对路径实时过滤
   - 分类与搜索可以叠加使用
   - **文件夹** 下拉框可筛选具体子文件夹及其内容
   - 列表标题显示“当前显示 / 总数”
8. 双击列表中的 TLG / PIMG / PNG / WMV / OGG / Opus 可直接预览。

### 设置

- 顶部 **设置** 功能区可修改 KrkrDump 的输出目录。
- 点击 **保存设置** 后，会同时更新 `KrkrDump.json` 的 `outputDirectory`，并立即刷新抓取文件列表。
- **外部工具路径** 可分别手动指定：
  - KrkrDump 目录（包含 `KrkrDumpLoader.exe`、`KrkrDump.dll`、`KrkrDump.json`）
  - `ffmpeg.exe`
  - `PsbDecompile.exe`
- 留空时保持原有的自动检测顺序；手动路径会保存到程序目录的 `toolpaths.json`，启动时自动加载。
- **存档解析** 功能区已经预留，后续可在此接入 `.asd/.ksd` 等存档格式。

**打开输出文件夹** 通过 Windows Shell 打开目录；**刷新** 会重新读取 JSON 并扫描文件。

`krkrdump`、`FFmpeg`、`textout` 文件夹的查找顺序：程序目录、程序上一级目录、当前工作目录。若移动程序，请把这些文件夹一起放到程序旁边。

## 支持范围

- TLG5（`TLG5.0\0raw\x1a`）
- TLG6（`TLG6.0\0raw\x1a`，常规 Golomb 编码）
- PIMG（基于 PSB 容器，读取 `layers` 与 `*.tlg` 资源）
- PNG 图片
- WMV / MP4 视频（Windows Media Foundation 解码，支持全屏）
- OGG / Opus 音频（Concentus 托管解码）
- MP3 / WAV 音频（NAudio 解码）
- TJS / SLI / CSV / TXT 等脚本侧文本（内置只读预览）
- `.ks.scn` 剧本（PsbDecompile 反编译 + `texts` 对话提取）
- `.mtn` / PSB Motion（source 源贴图、RL 压缩、8 位调色板）
- 暂不支持加密的 PSB/PIMG、TLG6 的非 Golomb 编码方式

## 运行环境

`发布\Ena ULC.exe` 是 **单文件、框架依赖** 版本，需要安装
[.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)。

程序通过 `app.manifest` 配置为 **默认请求管理员权限**；启动时 Windows 会弹出 UAC 提示。

播放模块不需要 ffmpeg；仅 **WebP 图片导出、视频导出、音频导出** 需要 `FFmpeg\ffmpeg.exe`，当前工作区已经提供。

## 从源码构建

```powershell
dotnet build "Yoshino USC.csproj" -c Release
dotnet run --project "Yoshino USC.csproj"
```

重新生成单文件发布版：

```powershell
dotnet publish "Yoshino USC.csproj" -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "发布"
```

命令行方式（可选）：

```powershell
# TLG -> PNG
.\发布\Ena ULC.exe --convert .\input.tlg .\output.png

# 提取 PIMG 中的全部 TLG
.\发布\Ena ULC.exe --extract-pimg .\input.pimg .\output-folder
```

## 验证结果

- 示例 TLG 转换结果与参考 PNG 尺寸均为 **953 × 1632**，RGBA **逐像素完全一致**。
- 示例 PIMG 解析出 **8 个 TLG 图层**（Aa–Ah），全部可单独解码。
- 已验证 PNG 预览，以及 PNG/JPG/BMP/WEBP 图片导出。
- 已验证 WMV / MP4 视频播放、暂停/进度条控制与全屏进入/退出。
- 已验证进入全屏后从原播放位置继续，不会从头播放。
- 已验证进度条点击跳转（点击 80% 位置可直接跳到 8 秒）。
- 已验证空格暂停/恢复。
- 已验证 MP3 直接解码播放，播放期间 ffmpeg 进程数为 0。
- OGG/Opus 使用 Concentus 托管解码 + NAudio 播放，不调用 ffmpeg；MP3 等格式导出使用 ffmpeg。
- ffmpeg 视频/音频转换会显示实时百分比进度（0% → 100%）。
- 抓取文件分类、搜索过滤、`.ks.scn` 完整后缀识别已验证。
- 一键整理立绘已验证：`寧々`、`太一`、`寧々子` 等按 `.stand` 正确分组，TLG/sinfo/psd/stand 一并移动。
- 文件夹筛选已接入文件管理，可查看人物文件夹中的 TLG。
- 批量导出已实测：勾选 TLG 与 PNG 后成功导出为 PNG，错误数为 0。
- CG 差分已实测：`ev107a.pimg` 从 `cglist.csv` 匹配到 12 个差分，使用完整底图 `BE` 叠加各差分图层，输出完整 CG 画面；窗口为手动点击切换，无自动播放。
- 批量导出剧本已改为语言下拉框 + 对话预览确认；自动检测已改为优先尊重 `languages` 声明顺序，并增加简体/繁体用字统计。
- 设置中的 KrkrDump / FFmpeg / PsbDecompile 手动路径会保存到 `toolpaths.json`，并优先于自动检测。
- `.ks.scn` 已使用 `PsbDecompile` 实际反编译，成功从 `texts` 提取并显示 1542 句对话。
- `.mtn` 解包实测：`m2logo.mtn` 导出 38 张 PNG；`title_bg.mtn` 导出 14 张 PNG，包含 2028×1433 大图。
- `.mtn` 的 SD603 样本共 **45 张图片**，与 `示例文件\SD603#*.png` 参考图 **逐像素完全一致**；已修正无调色板 32 位图的 BGRA 通道顺序。
- MTN 动画已替换为纯 C# 实现：对 SD001 全部 29 个动作生成关键帧测试；呛咳动画导出验证为 1500×900、60 fps、180 帧、3 秒。
- 对照用户游戏录像抽取 8 个时间点，核对动作与构图；不宣称与游戏输出逐像素一致，也不猜测录像的动作切换时间表。
- `.mtn` 的动作列表成功解析出 35 个动作（Fase、Gnene2、Gude、SD603A 等）；**差分** 按钮可播放 `SD603A`→`SD603M` 完整差分。
- 游戏启动已改为 ShellExecute（等同拖入），并通过 ShellExecute 打开输出目录。
- 顶部三大功能区、KrkrDump/游戏进程监控、CPU/内存刷新、设置同步 JSON 已完成。
- 已配置默认以管理员身份运行。

## 项目结构

```
Tlg/TlgDecoder.cs        TLG 格式识别与公共校验
Tlg/Tlg5Decoder.cs       TLG5 解码、LZSS 解压与颜色还原
Tlg/Tlg6Decoder.cs       TLG6 解码（Golomb / 色度滤镜）
Tlg/PngWriter.cs         原子写入 PNG
Pimg/PsbFile.cs          最小化 PSB 容器解析
Pimg/PimgFile.cs         PIMG 图层与 TLG 资源提取
Pimg/PimgExporter.cs     单个 / 批量导出 TLG
Pimg/CgDiffService.cs    读取 cglist、合成完整 CG 差分帧
Media/FfmpegLocator.cs   定位 ffmpeg
Media/MediaExporter.cs   WMV/音频格式转换
Media/OpusPreviewDecoder.cs  旧的整体 WAV 预解码实现（保留作兼容路径）
Media/OpusWaveStream.cs       按 Ogg Opus 包流式解码的 NAudio WaveStream
Media/AudioPreviewPlayer.cs  NAudio 音频播放、暂停与进度控制
Media/ImageExporter.cs   PNG/JPG/BMP/WEBP 导出
Media/MediaTemp.cs       可写的临时缓存目录
Script/PsbScriptService.cs  调用 PsbDecompile、解析 texts 对话与反编译代码
Text/TextPreviewService.cs   TJS/SLI/CSV/TXT 文本识别与只读预览
Mtn/MtnDecoder.cs        MTN source 贴图、RL 解压与 PNG 导出
Mtn/MtnMotionService.cs  动作列表元数据
Mtn/MtnAnimationRenderer.cs  纯托管时间线与二维渲染
UI/MtnAnimationView.xaml(.cs)  主预览区内嵌播放、动作切换及 PNG/MP4 导出
UI/SequencePlayerWindow.xaml  CG 差分 / MTN 图片播放窗口
Dump/KrkDumpConfig.cs    定位 KrkrDump、读取 JSON 输出目录
Dump/DumpFileScanner.cs  抓取文件分类与扫描
Dump/TachieOrganizer.cs  角色识别与立绘文件整理
Dump/SoundListService.cs BGM 内部文件名与真实曲名映射
Batch/BatchExporter.cs   勾选文件的批量转换与导出
Batch/ConversionTask.cs  转换任务、状态与进度模型
Tools/ToolPaths.cs       外部工具路径设置与持久化
UI/ToastWindow.xaml      深色圆角通知提示
MainWindow.xaml          界面布局（提取 / 存档解析 / 设置）
MainWindow.xaml.cs       转换、预览、媒体播放、进程监控、设置
Save/SaveFileService.cs  Kirikiri 存档/脚本还原与预览
Amv/AmvDecoder.cs        AJPM/AlphaMovie 解码与 MP4 缓存转换
app.manifest             默认管理员权限清单
发布/Ena ULC.exe         可直接运行的程序
```

TLG 解码算法来自 KiriKiri 原始 TVP 实现（W.Dee）；
PSB/PIMG 结构参考 FreeMote 与 yuzu-pimg 的公开实现。

开源协议没想好，后续再说吧，只要不商业使用就行
