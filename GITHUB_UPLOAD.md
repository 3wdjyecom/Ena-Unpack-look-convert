# GitHub 上传清单

## 推荐许可证

本项目使用 **PolyForm Noncommercial License 1.0.0**。

它允许：

- 非商业使用
- 为非商业目的修改源码
- 在非商业范围内分发原始或修改版本

它不允许：

- 商业使用

所有版本必须保留：

```text
Required Notice: Copyright (c) 2026 breader1
```

注意：这属于 **source-available（源码可见）** 协议，不是 OSI 定义的开源协议。  
真正的开源协议必须允许商业使用、修改和再分发，无法同时满足“禁止商用”的要求。

完整协议见根目录 `LICENSE`。

---

## 必须上传

### 根目录文件

```text
.gitignore
GITHUB_UPLOAD.md
LICENSE
MODIFICATION_POLICY.md
README.md
THIRD-PARTY-NOTICES.txt
原理解析.md
交接说明.md
App.xaml
App.xaml.cs
AssemblyInfo.cs
MainWindow.xaml
MainWindow.xaml.cs
Yoshino USC.csproj
Yoshino USC.sln
app.manifest
```

### 源码目录

```text
Amv/
Assets/
Batch/
Dump/
Media/
Mtn/
Pimg/
Save/
Script/
Text/
Tlg/
Tools/
UI/
```

### 可选

```text
docs/
```

`docs/` 是 README 中截图使用的目录，可以上传；如果不想公开截图，可以不上传，同时删除 README 中的图片引用。

---

## 不要上传

```text
不上传/
.vs/
bin/
obj/
发布/
textout/
FFmpeg/
krkrdump/
示例文件/
amv_work/
*.user
*.zip
toolpaths.json
.media_cache/
.scn_cache/
.amv_cache/
```

原因：

- `不上传/`：所有本地运行依赖、编译产物和测试素材的归类目录
- `bin/`、`obj/`：编译产物（本地通过目录联接仍可正常编译）
- `textout/`：外部 FreeMote 工具，按其自身许可证单独分发
- `FFmpeg/`、`krkrdump/`：第三方二进制工具，不应和主源码一起上传
- `示例文件/`、`amv_work/`：测试素材和临时文件
- `toolpaths.json`：本机路径配置
- `*.user`：IDE 本地配置
- `*.zip`：本地打包文件

---

## 上传前检查

1. 确认根目录有 `LICENSE`
2. 确认没有 `Formats.dat`、游戏密钥、游戏素材或签名文件
3. 确认没有 `bin`、`obj`、`发布`、`textout`、`FFmpeg`
4. 检查 `README.md` 中没有本机绝对路径
5. 检查 `toolpaths.json` 没有被加入 Git
6. 如果使用了第三方代码，保留 `THIRD-PARTY-NOTICES.txt`
