# MTN 动画渲染（2026-12-07）

## 新入口

打开 `.mtn` → 下方动作下拉框 → **动画渲染**。直接在主预览区播放，默认不循环，播完停在末帧；旧外部渲染器与独立播放窗口入口均已移除。

- 当前动作实时播放、暂停、逐帧、拖动进度；60/30fps（默认30，时间线始终60tick/秒）。预览最高720px宽，PNG/MP4保持原分辨率。
- 原生画布、透明棋盘；独立效果不自动叠加推测底图。
- PNG 当前帧保留透明；MP4 动画透明区域黑色，依赖 FFmpeg。
- 导出完整一遍、首段一次+循环三次，或指定时长；无内置循环的动作从头重复。
- 完整动作巡览只是按 motion 列表原序播放，不代表游戏演出顺序；导出只针对当前动作。
- ←/↑/PageUp 上一动作，→/↓/PageDown 下一动作，首尾不绕回；Shift+←/→暂停逐帧，空格暂停/继续，Esc暂停或取消导出。导出/巡览设置位于默认折叠面板。切换文件或源图会停止和释放播放器。

## 格式研究

MTN 是 Motion PSB，`source` 存贴图，`object/<角色>/motion` 存动作。
本次 SD001 画布1500×900，29动作，148递归图层、371层关键帧。
游戏录像是33.81秒1024×616的录屏：它是多个motion由游戏脚本切换后的演出，不是一个名为main的长motion。
MTN本体没有该录像全局编排表，因此不能单凭这一个文件重建全部切换时机。

关键处理：

1. 原始source路径用于查图，导出文件名不得回用为资源ID；名称表有UTF-8字节被解释成Latin-1的情况，保留原始+修复两份索引。
2. 图像使用source.originX/Y，而非裁剪后的宽高中心；frame.ox/oy另加在变换枢轴上。
3. 关键帧type0隐藏，type2保持，type3插值；coord/angle/zoom分别使用ccc/acc/zcc曲线，角度短弧。曲线是x(t),y(t)，需要反解x。
4. 时间单位为每秒60 tick。intro=[0,loopTime)，loop=[loopTime,lastTime)；loopTime=-1表示不内置循环。
5. clip源是中心32×32基准；clip层的inheritMask含0x00400000，子图层跳过它的变换继承，但保留裁剪。
6. 嵌套motion的局部时间=父时间−当前关键帧time+motion.timeOffset，再按子motion循环规则折返。
7. 样本priority为逆DFS索引，原生倒序使用，所以绘制为父→子DFS。自定义排序目前提示不完整而不宣称支持。
8. 普通帧使用WPF合成；multiply/add/screen等使用预乘alpha像素路径。样本bm19低4位=3，是multiply。

## 研究资料（外部源码仅用于核实格式语义）

- [FreeMote](https://github.com/UlyssesWu/FreeMote)：PSB容器及静态Motion工具。许可证CC BY-NC-SA 4.0；新渲染器没有复制其静态painter或运行FreeMote。
- [kirikiroid2-web Motion runtime](https://github.com/fenghengzhi/kirikiroid2-web/tree/master/cpp/plugins/motionplayer)：用于核实时间、继承、原点和混合语义。
- [PlayerUpdateLayerEval.cpp](https://github.com/fenghengzhi/kirikiroid2-web/blob/master/cpp/plugins/motionplayer/PlayerUpdateLayerEval.cpp)：mask/default、插值、inheritFlags。
- [PlayerUpdateGeometry.cpp](https://github.com/fenghengzhi/kirikiroid2-web/blob/master/cpp/plugins/motionplayer/PlayerUpdateGeometry.cpp)：origin+ox/oy、clip32基准。
- [NodeTree.cpp](https://github.com/fenghengzhi/kirikiroid2-web/blob/master/cpp/plugins/motionplayer/NodeTree.cpp) 和 [PlayerRenderItems.cpp](https://github.com/fenghengzhi/kirikiroid2-web/blob/master/cpp/plugins/motionplayer/PlayerRenderItems.cpp)：层级与priority。
- [该仓库LICENSE](https://github.com/fenghengzhi/kirikiroid2-web/blob/master/LICENSE)：混合第三方授权，不能仅按README的MIT描述直接移植整个runtime。本项目是基于样本和数学语义的独立C#实现，没有移植/捆绑该原生引擎。

## 验证记录

- SD001 29 motions各0/15/30/60/90/120/150/179 tick采样可渲染。
- SD001AC t30与t90完全一致，intro t0与loop t60不相同；验证首段和循环。
- SD001CG t0→t59有55640像素变化，不是静态换图。
- SD001EB无loop时，显式重复t0/t60/t120相等；各段内部仍有动作。
- SD001CG 180帧经相同FFmpeg参数编码；ffprobe核实1500×900、60fps、180帧、3秒。
- 对录像1/5/9/13/17/21/25/29秒抽样，用全部渲染关键帧匹配动作；匹配到普通、注意、持杯、香味、呛咳、苦味、EA和ED特写。缩放到录像分辨率后RGB平均绝对误差约3～4/255。录屏缩放/压缩/光标等不等价于原帧，不能据此宣称像素完全一致。
- 临时诊断/样本产物留在obj/mtn-research（不上传目录），不把游戏资源放进发布包。

## 边界

这是二维MTN渲染子集，不是完整E-mote模拟器：网格、粒子、脚本事件、3D坐标和自定义层序目前不完整。
文件中遗留的`motion/SD001/nanami_loop`及`src/SD001_/さ1as`等引用在该样本里没有定义，打开时会提示，无法凭空补齐。
不自动执行游戏脚本、不猜测角色状态、不调用游戏DLL。更多游戏若包含新格式，应扩展渲染器并新增测试，而不是静默宣称兼容。
