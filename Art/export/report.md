# 美术流水线问题报告

由 `tools/art_pipeline.py` 生成，不要手改。清单 118 张，源图 118 张，导出 121 张（含派生图 3 张）。

## 问题

- `bg_snowtown_board_01`：原图不够大：导出 1920×1080，规格长边 2560（原图 1920×1080）
- `building_common_lv1_01`：边缘残留背景灰的比例 8%，检查抠图
- `building_common_lv3_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `building_common_lv4_01`：边缘残留背景灰的比例 6%，检查抠图
- `card_fate_back_01`：边缘残留背景灰的比例 18%，检查抠图
- `card_fate_frame_01`：边缘残留背景灰的比例 15%，检查抠图
- `card_fate_frame_01`：中间有 2 个被包住的空洞判为背景，确认正确
- `char_doudou_avatar_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_doudou_avatar_02`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_doudou_avatar_03`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_doudou_portrait_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_lizi_avatar_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_lizi_avatar_01`：与 rembg 蒙版的重合度只有 74%，检查抠图
- `char_lizi_avatar_02`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_lizi_avatar_02`：与 rembg 蒙版的重合度只有 83%，检查抠图
- `char_lizi_avatar_03`：中间有 2 个被包住的空洞判为背景，确认正确
- `char_lizi_avatar_03`：与 rembg 蒙版的重合度只有 70%，检查抠图
- `char_lizi_avatar_04`：中间有 2 个被包住的空洞判为背景，确认正确
- `char_lizi_avatar_04`：与 rembg 蒙版的重合度只有 77%，检查抠图
- `char_lizi_portrait_01`：中间有 2 个被包住的空洞判为背景，确认正确
- `char_momo_avatar_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `char_momo_avatar_01`：与 rembg 蒙版的重合度只有 89%，检查抠图
- `char_momo_avatar_03`：删掉了 4 个小碎块，确认不是需要的细节
- `icon_buff_injunction_01`：中间有 4 个被包住的空洞判为背景，确认正确
- `icon_buff_spring_shoes_01`：中间有 2 个被包住的空洞判为背景，确认正确
- `icon_common_medal_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `icon_common_medal_02`：中间有 3 个被包住的空洞判为背景，确认正确
- `icon_common_medal_03`：中间有 1 个被包住的空洞判为背景，确认正确
- `icon_common_offline_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `icon_common_settings_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `icon_common_timer_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `icon_common_trustee_01`：边缘残留背景灰的比例 11%，检查抠图
- `tile_snowtown_amusement_01`：中间有 2 个被包住的空洞判为背景，确认正确
- `tile_snowtown_bakery_01`：边缘残留背景灰的比例 6%，检查抠图
- `tile_snowtown_bakery_01`：删掉了 2 个小碎块，确认不是需要的细节
- `tile_snowtown_book_01`：删掉了 1 个小碎块，确认不是需要的细节
- `tile_snowtown_candy_01`：边缘残留背景灰的比例 5%，检查抠图
- `tile_snowtown_candy_01`：删掉了 1 个小碎块，确认不是需要的细节
- `tile_snowtown_chance_01`：边缘残留背景灰的比例 8%，检查抠图
- `tile_snowtown_chance_01`：删掉了 1 个小碎块，确认不是需要的细节
- `tile_snowtown_fate_01`：边缘残留背景灰的比例 5%，检查抠图
- `tile_snowtown_fate_01`：删掉了 1 个小碎块，确认不是需要的细节
- `tile_snowtown_flower_01`：中间有 3 个被包住的空洞判为背景，确认正确
- `tile_snowtown_lake_01`：边缘残留背景灰的比例 5%，检查抠图
- `tile_snowtown_police_01`：边缘残留背景灰的比例 7%，检查抠图
- `tile_snowtown_station_01`：中间有 1 个被包住的空洞判为背景，确认正确
- `ui_game_ring_01`：中间有 1 个被包住的空洞判为背景，确认正确

## 派生图

- `ui_snowtown_thumb_01` ← `bg_snowtown_board_01`：地图缩略图，由棋盘底图缩小
- `ui_game_progressbg_01` ← `ui_game_progress_01`：进度条底槽：把彩色填充换成浅灰，程序在上面叠 Filled 的进度条
- `building_common_flagcloth_01` ← `building_common_flag_01`：地主旗的旗面（与旗同尺寸），按座位染色后叠在旗上
