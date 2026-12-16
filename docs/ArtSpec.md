# 美术资源规格 ArtSpec

> 出图清单和即梦提示词见 `Art/prompts/assets.md`（编号与本文一致）。
> 本文是 ⑨ 美术流水线（`tools/art_pipeline.py` + Unity 同步脚本）的依据。

## 1. 命名与目录

- 命名：`<类别>_<主题>_<名称>_<编号>`，全部小写，编号两位（CLAUDE.md 规则 9）。
- 主题：`snowtown`（雪绒镇）、`common`（通用）、`game`/`lobby`/`boot`/`match`/`charselect`/`result`（界面）、`chance`/`fate`（卡牌）、`skill`/`buff`（图标）。
- 角色头像：配表 `character.avatarArt` 写的是**前缀** `char_<角色>_avatar`，客户端拼上表情编号：`_01` 开心（默认）、`_02` 惊讶、`_03` 哭泣、`_04` 得意。

| 目录 | 内容 |
|---|---|
| `Art/source/<类别>/` | 即梦原图（中灰色纯色背景，PNG/JPG），按最终文件名命名 |
| `Art/export/<类别>/` | 流水线输出：透明 PNG、已裁边、已缩放 |
| `Art/prompts/` | 提示词、风格参考图 `style_ref/` |
| `Client/Assets/Art/<类别>/` | Unity 同步目标（由 Editor 脚本写入，不手改） |

## 2. 资源规格

尺寸指导出后**长边**（保持比例，⑨的脚本缩放）。PPU 用于世界空间精灵，UI 图片统一 PPU 100。

| 编号 | 类别 | 文件名模式 | 导出长边 | 透明 | 九宫格 | 用途 | PPU | 图集 |
|---|---|---|---|---|---|---|---|---|
| A01 | bg | bg_snowtown_board_01 | 2560 | 否 | 否 | 棋盘底图（世界） | 100 | 不入图集 |
| A02–A17 | tile | tile_snowtown_*_01 | 512 | 是 | 否 | 格子（世界，宽 2 单位） | 256 | board |
| B01–B04 | building | building_common_lv1–4_01 | 384 | 是 | 否 | 建筑（世界） | 256 | board |
| B05 | building | building_common_flag_01 | 128 | 是 | 否 | 地主旗，按座位染色 | 256 | board |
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
| G09–G10 | ui | ui_game_{progress,ring}_01 | 512 | 是 | G09 是 | 进度条、倒计时环 | 100 | ui |
| G11 | ui | ui_game_dice_01 | 256 | 是 | 否 | 骰子底（点数程序画） | 100 | ui |
| H01–H05 | ui | ui_*_bg_01 | 1920 | 否 | 否 | 全屏背景 | 100 | 不入图集 |
| — | ui | ui_snowtown_thumb_01 | 512 | 否 | 否 | 地图缩略图，由 A01 缩小生成 | 100 | 不入图集 |
| I01–I06 | fx | fx_common_*_01 | 128 | 是 | 否 | 粒子贴图（含飘雪） | 100 | fx |
| J01 | ui | logo_common_title_01 | 1024 | 是 | 否 | 标题 Logo（可选） | 100 | 不入图集 |

**九宫格边框**：写在 `Art/nineslice.json`（`{"ui_common_button_01": [左, 下, 右, 上], …}`，单位为导出后像素），Unity 同步脚本据此设置 Sprite Border；最终值在 Sprite Editor 里微调后回写这个文件。

## 3. 处理规则（⑨的流水线）

1. 抠图：`rembg` 去掉纯色背景（冬日版统一中灰色背景，避免白雪被当成背景抠掉；透明列为“否”的跳过）。
2. 裁边：裁掉全透明边，四周保留 **8 px** 留白。
3. 缩放：按上表长边缩放（只缩小不放大；原图不够大时写入问题报告）。
4. 检查并写入问题报告：文件名不符合规范、清单中缺失、清单外多出、尺寸不足、抠图后残留背景色（边缘像素接近灰色背景的比例过高）、透明图主体占比过小。

## 4. Unity 导入规则

| 项 | 设置 |
|---|---|
| Texture Type | Sprite (2D and UI)，Single |
| Pivot | 世界精灵（tile、building、pawn）用**底部中心**；其余居中 |
| Mesh Type | Full Rect（九宫格必须） |
| Mip Maps | 关闭 |
| Filter | Bilinear |
| Android 压缩 | **ASTC 6×6**；全屏背景和卡面插图用 ASTC 8×8 |
| Max Size | 2048（A01 为 4096） |
| 图集 | 按上表“图集”列生成 Sprite Atlas：`atlas_board`、`atlas_char`、`atlas_card`、`atlas_icon`、`atlas_ui`、`atlas_fx`；“不入图集”的单独加载 |

## 5. 统一风格

- 风格块（即梦中文）：Q 版卡通，**冬日雪景**（积雪、暖黄灯光、飘雪），2.5D 等距视角，明亮温暖的马卡龙配色，柔和赛璐璐阴影，干净的深棕色描边，圆润造型，欢乐温馨的城市主题，高品质手游素材，无文字，无水印。
- 光源统一**左上方**；世界物件统一等距角度（菱形宽:高 = 2:1）；UI 元素正面平视。
- 所有出图都带 `Art/prompts/style_ref/` 中的风格参考图；角色的棋子和头像带该角色立绘作为角色参考。
