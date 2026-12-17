# 美术流水线

规格见 `docs/ArtSpec.md`。整个流程分两步：

```
Art/source/<类别>/*.png   即梦原图（中灰背景）
        │  tools/art_pipeline.py      抠图、裁边、缩放、派生图、九宫格初值、问题报告
        ▼
Art/export/<类别>/*.png   透明 PNG + manifest.json + report.md
        │  Unity 菜单 Tools/Art/Sync Art   复制、导入参数、图集、缺图报告
        ▼
Client/Assets/Resources/GameRes/<类别>/*.png   运行时 ArtImage / ArtSprite 按名字加载
```

## 1. 安装（只需一次）

```bat
python -m venv tools\.venv
tools\.venv\Scripts\python -m pip install -r tools\requirements-art.txt
```

PyPI 慢的话加 `-i https://pypi.tuna.tsinghua.edu.cn/simple`。
第一次用到 rembg 时会自动下载 u2net 模型（176 MB，存到 `%USERPROFILE%\.rembg`）。

## 2. 运行流水线

```bat
tools\.venv\Scripts\python tools\art_pipeline.py              :: 只处理有变化的图（按内容哈希）
tools\.venv\Scripts\python tools\art_pipeline.py --all        :: 全部重做
tools\.venv\Scripts\python tools\art_pipeline.py --only "icon_*" --only ui_game_ring_01
tools\.venv\Scripts\python tools\art_pipeline.py --rembg-check  :: 每张透明图都和 rembg 蒙版核对（慢，约 3 秒/张）
```

跑完看 `Art/export/report.md`，内容包括：
- 缺图和多余的图
- 原图尺寸不够
- 抠图残留的灰边
- 被删掉的小碎块
- 被判为背景的空洞

### 抠图怎么做的

即梦原图都是中灰色纯色背景，主体有深棕色描边，所以用颜色抠图比 rembg 更干净。rembg 抠出来的边缘太软，整块面板都会变成半透明。

1. 用四周像素估出背景色。
2. 从画面边缘向内"漫水"，去掉与背景色相近的连通区域。漫水会顺带吃掉即梦画的灰色投影。
3. 被主体包住的灰色空洞（例如圆环中间）：颜色很接近背景时直接去掉，否则交给 rembg 判断。
4. 删掉远离主体的小碎块。
5. 边缘 2 px 内做半透明，并去掉混进边缘的灰色。

想调效果的话，阈值在脚本开头（`BG_TOL`、`SHADOW_*`、`HOLE_*`、`ISLAND_*`）。

## 3. 同步到 Unity

在 Unity 中执行 **Tools/Art/Sync Art**，也可以用命令行：

```bat
Unity.exe -batchmode -quit -projectPath Client -executeMethod DiceTycoon.Client.Editor.ArtSync.SyncBatch [-artForce]
```

这一步会做下面几件事：
- 只复制内容有变化的图，并删掉 GameRes 里已经没有源图的图片。
- 给图设置导入参数：Sprite、PPU、轴心（来自 `manifest.json`）、ASTC 压缩、九宫格边框（来自 `Art/nineslice.json`）。
- 重建 `Assets/Art/Atlases/atlas_*.spriteatlasv2` 这几个图集的成员。
- 写出 `Art/export/client_report.md`，列出配表、Prefab、场景和代码里用到了但还没有图的资源名，以及有图但还没被用到的图。

正式图放进 GameRes 后，运行时 `ArtImage` 和 `ArtSprite` 会按名字自动替换掉纯色占位，Prefab 和代码都不用改。

### 九宫格边框

流水线会给新的九宫格图估一个初值，写进 `Art/nineslice.json`。已有的条目它不会再改。

1. 在 Sprite Editor 里调好边框，点 Apply。
2. 执行 **Tools/Art/Write Back 9-Slice Borders**，把调好的值回写到 `Art/nineslice.json`。
3. 提交 `nineslice.json`。

注意：如果在回写前重新同步了这张图，边框会被 `nineslice.json` 里的旧值覆盖，所以调完要先回写。
