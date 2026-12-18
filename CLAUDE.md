# DiceTycoon（掷骰大亨）· 项目约定

手机端 3 人联网回合制地产经营桌游。设计文档在 `docs/`：GDD.md（玩法与数值）、EffectSystem.md（效果系统）、Architecture.md（架构与协议）、ConfigTables.md（配表）。开发计划见 `开发计划.md`。

## 目录
| 目录 | 内容 |
|---|---|
| `Shared/` | 纯 C# 规则库：netstandard2.1，**同时是 Unity 本地包**（package.json + DiceTycoon.Shared.asmdef） |
| `Shared/Config/`、`Shared/Data/` | Luban 生成的代码和数据，**禁止手改** |
| `Shared/Luban/` | Luban C# 运行时（第三方，来自 luban_examples） |
| `Shared/Protocol/` | 全部网络消息（MessagePack） |
| `Shared/Rules/` | 规则引擎、效果系统、AI |
| `Shared.Tests/` | xUnit |
| `Server/`、`Server.Tests/` | ASP.NET Core 权威服务器（.NET 10） |
| `BotClient/`、`Simulator/` | 联网机器人、AI 对打模拟器 |
| `Tables/` | `Defines/*.xml`（schema，程序维护）、`Datas/*.xlsx`（正式数据，策划维护）、`TestDatas/*.xlsx`（规则测试用的固定数据）、`gen.bat` |
| `Client/` | Unity 2022.3 工程 |
| `tools/` | 脚本；`tools/luban/` 由 `tools/get_luban.ps1` 下载，不进 git |

## 硬性规则
1. **服务器权威**：客户端只发 Intent，服务器调用 Shared 规则执行，产出带递增 seq 的 GameEvent。客户端不运行规则、不计算结果。
2. **规则只写在 Shared**，并且 Shared **禁止引用 UnityEngine**。
3. **Shared 只能用 C# 9**（Unity 2022.3 的上限）：不能用文件范围 namespace、`record struct`、`required`、全局 using、`init`（netstandard2.1 缺 IsExternalInit）、集合表达式等。其他工程（.NET 10）不受限制。
4. **随机数只能通过可注入的 `IRandom`**（`Shared/Rules/IRandom.cs`）；测试和 Simulator 用 `SeededRandom` 固定种子，保证可复现。不要用 `System.Random`。
5. **规则改动必须有 xUnit 测试**，先写测试再实现。
6. **Luban 生成的代码禁止手改**：改 `Tables/Defines/*.xml` 或 `Tables/Datas/*.xlsx`，然后运行 `Tables/gen.bat`。
7. **消息定义在 `Shared/Protocol`**，新消息必须在 `ProtocolSerializer` 登记；`UnionTag` 和 `Key` 编号只能追加，不能修改。
8. **中文注释**；提交信息用中文。
9. **美术资源命名**：`<类别>_<主题>_<名称>_<编号>`，例如 `tile_snowtown_bakery_01`、`char_maimai_portrait_01`；**只能通过 AssetService（`App.Assets`，YooAsset 实现）加载**。

## 技术细节
- **MessagePack v4**：类型标 `[MessagePackObject]`，成员标 `[Key(n)]`；多态用 `[UnionTag(typeof(X), n)]`（netstandard 不支持泛型特性写法）。序列化统一用 `ProtocolSerializer.Options`（`DefaultAot`，兼容 IL2CPP）。源码生成器会在编译期检查错误。
- **GameEvent** 基类的 `Key(0)` 是 `Seq`，派生类字段从 `Key(1)` 开始。
- **bin/obj 输出到 `artifacts/`**（`Directory.Build.props` 的 `UseArtifactsOutput`），避免 Unity 把 `Shared/obj/*.cs` 当源码编译。不要删除这个设置。
- **配表数据**：`Shared/Data/*.bytes` 会复制到引用方输出目录的 `Data/`，用 `ConfigLoader.LoadDefault()` 加载。
- **规则测试用固定配表**：`Tables/TestDatas` → `Shared.Tests/TestData`（`TestGame.Tables`），调数值不会破坏规则测试；只有 `ConfigTableTests` 检查正式数据。改 schema 后两份 xlsx 都要更新。
- **服务器**：时间只用注入的 `TimeProvider`；参数集中在 `ServerSettings`（来自配表）；每个房间用一个 `Channel` 串行处理，房间内不加锁。SQLite 文件和 `Server/logs/` 不进 git；目前用 `EnsureCreated` 建表（还没有迁移，改表结构就删除 db 文件）。
- **服务器集成测试**：`TestServerFactory` = 真实 Program + `FakeTimeProvider` + 临时 SQLite；用 `AdvanceAsync` 推进虚拟时钟（会等房间处理完）。默认放宽心跳和限流，网关测试用 `RealHeartbeatAndRateLimit = true`；排查问题时设置环境变量 `DT_TEST_LOG=<文件>` 输出服务器日志。
- **客户端场面模型**：`Shared/Client/ClientGame` 只应用事件、不运行规则；新增或修改事件时同步更新它，`ClientGameTests` 会逐字节比对快照。
- **联网回归**：`powershell -ExecutionPolicy Bypass -File tools\regression.ps1`（BotClient 4 个场景 + 回放核对，详见 Architecture §5.9）；改服务器或协议后要跑。`GameRecords` 表新增了 `Replay` 列，旧的 `Server/dicetycoon.db` 要删除重建。
- **本机联调**：`run-server.bat [端口]` 监听 `0.0.0.0:5294`，手机连 `ws://<电脑局域网IP>:5294/ws`。
- **数值平衡**：`dotnet run --project Simulator -- --games 1000 --seed 1`，结果和 CSV 在 `sim_out/`；目标是平均 20–30 轮、角色胜率差 < 8%，调整记录写在 GDD §13。
- **Excel 中的效果规则**（多态 bean 写在单元格里）：
  - 一条规则：`触发器;目标;效果1|效果2;条件1|条件2`，没有条件时省略最后一段（条件必须放在最后，因为空段会被 Luban 忽略）
  - 多条规则：用 `/` 分隔
  - 多态 bean：`类型名,参数1,参数2`，例如 `ModifyAmountPercent,-15`、`ChosenOwnProperty,-1,true,false`
  - 例：`OnBeforeBuy;Self;ModifyAmountPercent,-15;IsSubjectSelf`

## 常用命令
```bat
dotnet build DiceTycoon.sln
dotnet test
Tables\gen.bat                 :: Excel → Shared/Config + Shared/Data
dotnet run --project Simulator
```
Unity：打开 `Client/`；Shared 以本地包 `com.dicetycoon.shared` 引用（`Client/Packages/manifest.json` 中的 `file:../../Shared`）；MessagePack 通过 NuGetForUnity 安装（`Client/Assets/packages.config`）。UniTask、NativeWebSocket 用 manifest 里的 git 地址；DOTween 从 Asset Store 手动导入。
- **客户端 UI**：Prefab、场景（Boot/Lobby/Game）、`GameData/ConfigBundle.asset` 都由菜单 **Tools/Build UI**（`Assets/Scripts/Editor/UIBuilder.cs`）生成，不要手改。改了配表要重新生成 ConfigBundle（Tools/Rebuild Config Bundle）。全局服务通过 `App.*` 访问。结构见 Architecture §7。**MonoBehaviour / ScriptableObject 必须一个类一个文件，且文件名与类名相同**，否则存进 Prefab 或场景时组件会丢失。
- **音频**：`python tools/audio_gen.py` 合成全部音效和 BGM 到 `Client/Assets/GameRes/sfx|bgm/`（只用标准库，可复现）；事件和音效的对应关系在 `Tables/Datas/sound.xlsx`（TbSound），加音效只改表。详见 Architecture §7.7。
- **打 Android 包**：先关闭 Unity 编辑器，`"D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe" -batchmode -quit -projectPath Client -buildTarget Android -executeMethod BuildScript.BuildAndroidDev -logFile build.log`，APK 在 `Client/Builds/Android/`（不进 git）。真机测试按 `docs/真机测试清单.md`。界面 Prefab 根节点自带 `SafeAreaFitter`，全屏背景节点要命名为 Background / Mask / Dim 才会铺满刘海区域（Architecture §7.8）。
- **热更新**（详见 `docs/HotUpdate.md`）：HybridCLR + YooAsset。`DiceTycoon.Launcher`（`Client/Assets/Launcher`）是 AOT 启动器，**改它必须打整包并提高 bundleVersion**；Shared 和 Client 是热更新程序集。Build Settings 只有 `Launch` 场景；挂热更新脚本的场景、Prefab、ScriptableObject **不能放进 `Resources/` 或 Build Settings**，美术音频放 `Assets/GameRes/<类别>/`。改了客户端会用到的 Shared 内容（协议、事件、ClientGame、配表结构）要把 `ProtocolInfo.Version` +1。出热更新：`tools\build-hotupdate.ps1 -Publish`（或 Tools/HotUpdate/Build Hot Update → `tools\publish-hotupdate.ps1 -Cloud`）；打整包后 AOT 快照 `Client/HotUpdateBase/<平台>/<版本>/` 必须提交进 git；操作步骤和新电脑准备见 `docs/UpdateGuide.md`；服务器在 `/hotupdate/` 提供文件（`Server:HotUpdateRoot`，默认 `Server\hotupdate\`，不进 git）。
- **云服务器部署**（详见 `docs/Deploy.md`）：阿里云轻量服务器上的 Docker 容器 `dicetycoon`，数据在 `/srv/dicetycoon/`。部署 `tools\deploy-server.ps1`，发布热更新 `tools\publish-hotupdate.ps1 -Cloud`；服务器地址在 `tools\deploy.local.json`（不进 git）。
- **客户端 PlayMode 测试**：先运行 `run-server.bat`，再到 Test Runner → PlayMode 运行（服务器地址可用环境变量 `DT_TEST_SERVER` 指定）。
