# 美术资源规格 ArtSpec

> 出图清单和即梦提示词见 `Art/prompts/assets.md`（编号与本文一致）。
> 本文是 ⑨ 美术流水线（`tools/art_pipeline.py` + Unity 菜单 Tools/Art）的依据，使用方法见 `tools/README_art.md`。

## 1. 命名与目录

- 命名：`<类别>_<主题>_<名称>_<编号>`，全部小写，编号两位（CLAUDE.md 规则 9）。
- 主题：`snowtown`（雪绒镇）、`common`（通用）、`game`/`lobby`/`boot`/`match`/`charselect`/`result`（界面）、`chance`/`fate`（卡牌）、`skill`/`buff`（图标）。
- 角色头像：配表 `character.avatarArt` 写的是**前缀** `char_<角色>_avatar`，客户端拼上表情编号：`_01` 开心（默认）、`_02` 惊讶、`_03` 哭泣、`_04` 得意。

| 目录 | 内容 |
|---|---|
| `Art/source/<类别>/` | 即梦原图（中灰色纯色背景，PNG/JPG），按最终文件名命名 |
| `Art/export/<类别>/` | 流水线输出：透明 PNG、已裁边、已缩放；另有 `manifest.json`（导入参数）、`report.md`（问题报告）、`client_report.md`（客户端缺图报告） |
| `Art/prompts/` | 提示词 |
| `Art/nineslice.json` | 九宫格边框（流水线给初值，Sprite Editor 调好后回写） |
| `Client/Assets/GameRes/<类别>/` | Unity 同步目标（Tools/Art/Sync Art 写入，不手改）；`AssetService` 按名字从这里加载 |
| `Client/Assets/Art/Atlases/` | 图集 `atlas_*.spriteatlasv2`（同步时按清单重建成员） |

## 2. 资源规格

尺寸指导出后**长边**（保持比例，⑨的脚本缩放）。PPU 用于世界空间精灵，UI 图片统一 PPU 100。

| 编号 | 类别 | 文件名模式 | 导出长边 | 透明 | 九宫格 | 用途 | PPU | 图集 |
|---|---|---|---|---|---|---|---|---|
| A01 | bg | bg_snowtown_board_01 | 2560 | 否 | 否 | 棋盘底图（世界） | 100 | 不入图集 |
| A02–A17 | tile | tile_snowtown_*_01 | 512 | 是 | 否 | 格子（世界，宽 2 单位；轴心在顶面菱形中心，由流水线量出） | 256 | board |
| B01–B04 | building | building_common_lv1–4_01 | 384 | 是 | 否 | 建筑（世界） | 256 | board |
| B05 | building | building_common_flag_01 | 128 | 是 | 否 | 地主旗（旗杆 + 雪堆，不染色） | 256 | board |
| — | building | building_common_flagcloth_01 | 128 | 是 | 否 | 旗面（派生：从 B05 取出、转灰阶，与 B05 同尺寸），按座位染色后叠在 B05 上 | 256 | board |
| C01–C04 | char | char_*_portrait_01 | 1152 | 是 | 否 | 选角、结算立绘 | 100 | 不入图集 |
| C05–C08 | char | char_*_pawn_01 | 256 | 是 | 否 | 棋子（世界，约 1 单位） | 256 | char |
| C09–C24 | char | char_*_avatar_01–04 | 256 | 是 | 否 | 头像 | 100 | char |
| D01–D04 | card | card_{chance,fate}_{back,frame}_01 | 768 | 是 | 否 | 卡背、卡框 | 100 | card |
| D05–D24 | card | card_{chance,fate}_*_01 | 512 | 否 | 否 | 卡面插图 | 100 | 不入图集 |
| E01–E08 | icon | icon_skill_*_01 | 192 | 是 | 否 | 技能按钮 | 100 | icon |
| E09–E13 | icon | icon_buff_*_01 | 128 | 是 | 否 | 状态角标 | 100 | icon |
| F01–F12 | icon | icon_common_*_01 | 128 | 是 | 否 | 通用图标 | 100 | icon |
| G01–G03 | ui | ui_common_button_01–03 | 480 | 是 | 是 | 主/次/危险按钮 | 100 | ui |
| G04–G08 | ui | ui_common_{dialog,panel,banner,toast}_01、ui_game_playercard_01 | 1024 | 是 | 是 | 面板类 | 100 | ui |
| G09–G10 | ui | ui_game_{progress,ring}_01 | 512 | 是 | 否 | 进度条（用作 Filled 填充）、倒计时环（Radial Filled） | 100 | ui |
| — | ui | ui_game_progressbg_01 | 512 | 是 | 否 | 进度条底槽（派生：G09 的彩色填充换成浅灰） | 100 | ui |
| G11 | ui | ui_game_dice_01 | 256 | 是 | 否 | 骰子底（点数程序画） | 100 | ui |
| H01–H05 | ui | ui_*_bg_01 | 1920 | 否 | 否 | 全屏背景 | 100 | 不入图集 |
| — | ui | ui_snowtown_thumb_01 | 512 | 否 | 否 | 地图缩略图，由 A01 缩小生成 | 100 | 不入图集 |
| I01–I06 | fx | fx_common_*_01 | 128 | 是 | 否 | 粒子贴图（含飘雪） | 100 | fx |
| J01 | logo | logo_common_title_01 | 1024 | 是 | 否 | 标题 Logo | 100 | 不入图集 |
| K01–K02 | ui | ui_charselect_{title,starting}_01 | 1024 | 是 | 否 | 选角界面标题「选择角色」、提示「即将开始」（字画在图里） | 100 | 不入图集 |
| K03 | ui | ui_common_badge_01 | 256 | 是 | 否 | 倒计时圆章底板（数字程序画） | 100 | ui |

**九宫格边框**（G01–G08）：写在 `Art/nineslice.json`（`{"borders": [{"name": "ui_common_button_01", "border": [左, 下, 右, 上]}, …]}`，单位为导出后像素，含 8 px 留白），Unity 同步时据此设置 Sprite Border。流水线只给没有条目的图估初值；在 Sprite Editor 里调好后用 Tools/Art/Write Back 9-Slice Borders 回写。

规格（导出长边、透明、九宫格、轴心、PPU、图集、压缩）在 `tools/art_pipeline.py` 的 `RULES` 里，改规格时两边一起改。

## 3. 处理规则（⑨的流水线）

1. 抠图（透明列为“否”的跳过）：用四周像素估出背景色，从画面边缘向内漫水，去掉与背景色相近的连通区域。深棕描边会挡住漫水，所以白雪和浅灰烟雾不会被误抠。
   - 投影：即梦画的灰色投影（低饱和、比背景暗）跟着背景一起去掉。
   - 空洞：被主体包住的灰色空洞（如圆环中间），颜色很接近背景时直接判为背景，否则交给 `rembg` 判断。
   - 不直接用 `rembg` 的蒙版：它的边缘太软，整块面板会变成半透明。
   - 边缘 2 px 内做半透明，并反预乘去掉混进来的灰色；远离主体的小碎块删掉。
2. 裁边：裁掉全透明边，四周保留 **8 px** 留白。
3. 缩放：按上表长边缩放（只缩小不放大，预乘后缩放避免灰边；原图不够大时写入问题报告）。
4. 派生图：地图缩略图、进度条底槽、地主旗旗面（见上表）。
5. 检查并写入问题报告 `Art/export/report.md`：
   - 文件名不符合规范、放错目录
   - 清单中缺失、清单外多出
   - 尺寸不足
   - 抠图后边缘残留背景灰
   - 主体占比过小
   - 删掉的碎块、判为背景的空洞
   - 与 rembg 蒙版差异大（`--rembg-check`）

## 4. Unity 导入规则

| 项 | 设置 |
|---|---|
| Texture Type | Sprite (2D and UI)，Single |
| Pivot | 格子用**顶面菱形中心**（流水线量出，写在 manifest）；建筑、旗、棋子用**底部中心**；其余居中 |
| Mesh Type | Full Rect（九宫格必须；其余也用矩形） |
| Mip Maps | 关闭 |
| Filter | Bilinear |
| Android 压缩 | **ASTC 6×6**；全屏背景和卡面插图用 ASTC 8×8 |
| Max Size | 2048（A01 为 4096） |
| 图集 | 按上表“图集”列生成 Sprite Atlas V2：`atlas_board`、`atlas_char`、`atlas_card`、`atlas_icon`、`atlas_ui`、`atlas_fx`（不旋转、不紧密打包，padding 4）；“不入图集”的单独加载 |

## 5. 统一风格

- 风格块（即梦中文）：Q 版卡通，**冬日雪景**（积雪、暖黄灯光、飘雪），2.5D 等距视角，明亮温暖的马卡龙配色，柔和赛璐璐阴影，干净的深棕色描边，圆润造型，欢乐温馨的城市主题，高品质手游素材，无文字，无水印。
- 光源统一**左上方**；世界物件统一等距角度（菱形宽:高 = 2:1）；UI 元素正面平视。
- 每张图用哪张参考图、什么强度，以 `Art/prompts/assets.md` 里写的为准（早期的 3D 黏土风格参考图 `style_ref_01` 已不用）；角色的棋子和头像带该角色立绘作为角色参考。
