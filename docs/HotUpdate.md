# 热更新（HybridCLR + YooAsset）

代码用 HybridCLR 热更新，资源（场景、Prefab、配表、美术、音频，以及热更新 DLL 本身）用 YooAsset 打包下载。
热更新文件由游戏服务器在 `/hotupdate/` 下提供，一台服务器就够了。

> 日常操作步骤（改完代码怎么发布、新电脑怎么准备）见 [UpdateGuide.md](UpdateGuide.md)；本文讲原理和约定。

## 1. 结构

| 部分 | 位置 | 能否热更新 |
|---|---|---|
| `DiceTycoon.Launcher`（启动器、`HotUpdateInfo`、`ServerAddress`） | `Client/Assets/Launcher/` | **不能**（AOT，在安装包里） |
| `DiceTycoon.Shared`（规则、协议、配表代码、`ClientGame`） | `Shared/` | 能 |
| `DiceTycoon.Client`（App、界面、表现……） | `Client/Assets/Scripts/` | 能 |
| Boot / Lobby / Game 场景、Prefab | `Assets/Scenes`、`Assets/Prefabs` | 能（场景在资源包里，Prefab 随场景打包） |
| 配表 | `Assets/GameData/ConfigBundle.asset` | 能 |
| 美术、音频 | `Assets/GameRes/<类别>/` | 能 |
| 第三方（UniTask、NativeWebSocket、MessagePack、YooAsset、HybridCLR） | 包 / NuGet | 不能 |

- **Build Settings 里只有 `Launch` 场景**。挂了热更新脚本的场景和 Prefab 只能放在资源包里，不能放进 Build Settings 或 `Resources/`。
- `Resources/` 下只能放 AOT 类型的资源（目前只有 `LauncherConfig.asset`）。
- 资源名就是 YooAsset 的地址（按文件名寻址，规则见 CLAUDE.md 规则 9），统一通过 `App.Assets`（`IAssetService`）加载。
- 收集规则由 `Tools/HotUpdate/Setup` 生成（`Assets/AssetBundleCollectorSetting.asset`），不要在 YooAsset 窗口里手改。

### 启动流程（`Launcher`）
1. 初始化 YooAsset。真机用 HostPlayMode（安装包内置资源 + 远端更新）；编辑器用 EditorSimulateMode（`LauncherConfig.editorUseHostMode` 打开后，编辑器里也走真实下载）。
2. 请求版本 → 更新清单 → 下载差异文件。
   - 失败时弹窗：可以改服务器地址后重试，或者“离线进入”。离线时优先用上次更新成功的版本（已缓存），没有就用安装包内置的版本。
3. 补充 AOT 元数据，然后 `Assembly.Load` 热更新 DLL，顺序是 Shared → Client。编辑器里跳过这一步。
4. 从资源包加载 `Boot` 场景，交给 `App`。

热更新地址由服务器地址推导：`ws://host:port/ws` → `http://host:port/hotupdate/<平台>/<安装包版本>/DefaultPackage/`。
所以玩家在设置里改了服务器地址，下次启动就从新地址检查更新。

编辑器里直接运行 Lobby / Game 场景、跑 PlayMode 测试时，不经过启动器，`App` 退回 `EditorAssetService`（AssetDatabase）。

### 版本
| 版本 | 在哪 | 什么时候变 |
|---|---|---|
| 安装包版本 | Player Settings `bundleVersion` | AOT 部分变化时（见 §3），**必须**提高并打整包 |
| 资源版本 | 打包时生成，格式 `yyyyMMdd-HHmmss` | 每次出热更新包 |
| 协议版本 | `Shared/Protocol/ProtocolInfo.Version` | 改了客户端也会用到的 Shared 内容（协议、事件、`ClientGame`、配表结构）时 +1 |

- 热更新文件按安装包版本分目录存放，旧安装包不会拿到和自己 AOT 不匹配的热更新。
- 登录时服务器校验协议版本，不一致就返回 `VersionMismatch`，客户端提示“重启更新或安装新包”。

## 2. 第一次准备（每台电脑一次）
1. 打开 Unity。包管理器会拉取 HybridCLR（`v9.2.1`）和 YooAsset（`2.3.19`），需要能访问 GitHub。
2. 安装 HybridCLR：执行菜单 **HybridCLR/Installer...** → 安装。也可以用命令行：
   ```bat
   "D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe" -batchmode -quit -projectPath Client -executeMethod DiceTycoon.Client.Editor.HotUpdateBuilder.InstallHybridCLRBatch -logFile install.log
   ```
3. 执行 **Tools/Build UI**（会顺带执行 `Tools/HotUpdate/Setup`）。

## 3. 日常更新怎么选

| 改了什么 | 做法 |
|---|---|
| 客户端代码（`Client/Assets/Scripts`）、界面、Prefab、美术、音频 | 热更新 |
| 配表数值（`Tables/Datas`） | 热更新 + 部署服务器（两边用同一份配表） |
| Shared 规则 / 协议 / 事件 | `ProtocolInfo.Version` +1，热更新 + 部署服务器 |
| 只改服务器 | 只部署服务器 |
| 启动器（`Assets/Launcher`）、第三方包、Unity 版本、Player Settings、原生插件 | **整包**：先提高 `bundleVersion` |
| 热更新代码第一次用到某个 Unity / .NET 类型或方法 | 出热更新包时会检查，缺了就报错，这时改打整包 |

## 4. 打整包
```bat
"D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe" -batchmode -quit -projectPath Client -buildTarget Android -executeMethod BuildScript.BuildAndroidDev -logFile build.log
```
`BuildScript` 会先执行 `HotUpdateBuilder.PrepareFullBuild`：
1. HybridCLR Generate/All；
2. 把 DLL 拷到 `Assets/HotUpdate/Code`；
3. 打资源包，并复制进 StreamingAssets；
4. 把内置资源版本写进 `LauncherConfig`；
5. 把 AOT 快照存到 `Client/HotUpdateBase/Android/<bundleVersion>/`，内容包括：裁剪后的 AOT DLL、补充元数据列表 `patched-aot.txt`，以及安装包是否为 Development Build 的记录 `development.txt`。热更新 DLL 必须和安装包用同样的 development 选项编译，否则加载热更新代码时会闪退；出热更新包时按这个记录编译，不看编辑器里的设置。

最后才出 APK。整包自带全部资源，装好后不联网也能玩。

> AOT 快照是之后出热更新包的唯一依据，**打完整包要提交进 git**，这样任何电脑都能出这个版本的热更新包。还有玩家在用的版本，快照不要删。

整包也会在 `Client/Bundles/Android/` 生成对应的资源版本。如果服务器上还没有这个安装包版本的热更新目录，就发布一次（§5 第 2 步）。否则新装的玩家检查更新会失败，只能离线进入。

## 5. 出热更新并发布
1. 推荐用脚本（关闭编辑器后执行，加 `-Publish` 会直接发布到云服务器，见 [UpdateGuide.md](UpdateGuide.md)）：
   ```bat
   powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1
   ```
   也可以用 Unity 菜单 **Tools/HotUpdate/Build Hot Update (Android)**，或者直接调用命令行：
   ```bat
   "D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe" -batchmode -quit -projectPath Client -buildTarget Android -executeMethod DiceTycoon.Client.Editor.HotUpdateBuilder.BuildHotUpdateBatch -logFile hotupdate.log
   ```
   依次执行：重新生成 ConfigBundle → 编译热更新 DLL → 用 AOT 快照检查兼容性 → 打资源包。输出到 `Client/Bundles/Android/DefaultPackage/<资源版本>/`，`Client/Bundles/Android/latest.json` 记录这次的版本。
2. 发布：
   ```bat
   :: 本机服务器（run-server.bat）：写到 Server\hotupdate\
   powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1
   :: 云服务器（地址读 tools\deploy.local.json，见 docs/Deploy.md）
   powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1 -Cloud
   ```
   脚本先传资源文件，最后传 `DefaultPackage.version`。客户端看到新版本号时，对应的文件一定已经在服务器上了。
3. 如果这次改了 Shared 或配表：**发布后立刻部署服务器**。在两步之间登录的玩家会收到“版本不一致”，重启游戏就好。
4. 玩家下次启动时自动下载差异文件。进程内不能重新加载 DLL，所以已经在游戏里的玩家要重启才会生效。

## 6. 服务器
- `Server:HotUpdateRoot`：热更新文件目录，默认是内容根目录下的 `hotupdate`（`run-server.bat` 对应 `Server\hotupdate\`），不进 git。
- `*.version` 返回 `no-cache`；其他文件名带哈希，返回长期缓存。不提供目录列表。
- 以后上 CDN 时，把资源传到 CDN，再改 `HotUpdateInfo.RemoteRoot` 和 `Launcher.RemoteServices`（主地址指向 CDN，备用地址指回服务器）。注意启动器是 AOT 的，这个改动要打整包。

## 7. 常见问题
- **真机报 `MissingMethodException` 或 `ExecutionEngineException`**：热更新代码用到了被裁剪的 AOT 代码。照理应该被出包时的兼容性检查拦住；如果漏过了，就提高 `bundleVersion` 打整包。
- **场景或 Prefab 上的脚本丢失（Missing Script）**：挂热更新脚本的资源被放进了 Build Settings 或 `Resources/`。这类资源只能放在资源包里。
- **编辑器里资源找不到**：新目录要先执行 `Tools/HotUpdate/Setup`，并且要在 `GameRes` / `GameData` 收集范围内；资源名（文件名）不能重复。
