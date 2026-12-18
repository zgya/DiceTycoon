# 更新与部署操作手册

从“改完代码”到“玩家玩到新版本”的完整步骤，换一台电脑也能照着做。
原理见 [HotUpdate.md](HotUpdate.md)（热更新）和 [Deploy.md](Deploy.md)（云服务器）；本文只讲怎么操作。

---

## 0. 一张图看懂

```
 改代码（VSCode）
    │
    ├─ 客户端 / 美术 / 音效 ──────────► 出热更新包 ─► 发布热更新 ─────────────────► 玩家重启游戏自动更新
    │
    ├─ Shared 规则 / 协议 / 配表 ─────► 测试 ─► 出热更新包 ─► 发布热更新 ─► 部署服务器 ─► 玩家重启游戏
    │
    ├─ 只改服务器 ────────────────────► 测试 ─► 部署服务器
    │
    └─ 启动器 / 第三方包 / Unity 设置 ─► 提高 bundleVersion ─► 打整包 ─► 提交快照 ─► 发布热更新 ─► 玩家装新 APK
```

日常用到的三条命令（在仓库根目录执行）：
```bat
powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1 -Publish   :: 出热更新包并发布到云服务器
powershell -ExecutionPolicy Bypass -File tools\deploy-server.ps1              :: 部署服务器（会先跑测试）
powershell -ExecutionPolicy Bypass -File tools\regression.ps1                 :: 联网回归（改了服务器或协议后跑）
```

---

## 1. 新电脑准备（每台电脑一次）

### 1.1 安装软件
| 软件 | 说明 |
|---|---|
| Git | 拉代码；HybridCLR 安装时也要用 git |
| .NET SDK 10 | 编译、测试、发布服务器 |
| Unity Hub + **Unity 2022.3.62f3c1** | 版本必须一致。安装时勾选 **Android Build Support**（包括 OpenJDK、Android SDK & NDK）。出热更新包也要用到它 |
| Python 3 | 只有生成音效（`tools/audio_gen.py`）和美术流程才用到 |

Unity 装在别的路径时，在 1.4 的 `deploy.local.json` 里加上 `"unityPath"`。

### 1.2 拉代码，打开工程
```bat
git clone <仓库地址> DiceTycoon
cd DiceTycoon
git checkout <当前开发分支>
dotnet build DiceTycoon.sln
```
用 Unity Hub 打开 `Client/`。第一次打开时会自动下载 HybridCLR、YooAsset、UniTask 等包（需要能访问 GitHub），要等几分钟。

### 1.3 安装 HybridCLR
在 Unity 菜单执行 **HybridCLR → Installer...**，点 **安装**，等提示安装成功。

也可以关掉 Unity，用命令行安装：
```bat
"D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe" -batchmode -quit -projectPath Client -executeMethod DiceTycoon.Client.Editor.HotUpdateBuilder.InstallHybridCLRBatch -logFile install.log
```
装好的内容在 `Client/Library/HybridCLR/`。删掉 Library 后要重新安装。

### 1.4 配置云服务器访问
1. 生成 SSH 密钥（已经有 `%USERPROFILE%\.ssh\id_rsa.pub` 就跳过）：
   ```powershell
   ssh-keygen
   ```
   一路回车即可。
2. 把公钥加到服务器。需要服务器密码，忘了就在阿里云控制台 → 轻量应用服务器 → 设置密码：
   ```powershell
   type $env:USERPROFILE\.ssh\id_rsa.pub | ssh root@139.224.169.126 "mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 700 ~/.ssh && chmod 600 ~/.ssh/authorized_keys"
   ```
3. 验证免密登录（不用输密码就打印 `ok`）：
   ```powershell
   ssh root@139.224.169.126 "echo ok"
   ```
4. 新建 `tools\deploy.local.json`（不进 git）：
   ```json
   {
     "sshHost": "root@139.224.169.126",
     "remoteRoot": "/srv/dicetycoon"
   }
   ```
   Unity 不在默认路径时再加一行 `"unityPath": "E:\\Unity\\2022.3.62f3c1\\Editor\\Unity.exe"`。

### 1.5 检查清单
| 检查 | 命令 | 期望结果 |
|---|---|---|
| 代码能编译、测试通过 | `dotnet test` | 全部通过 |
| 能出热更新包 | 关闭 Unity → `tools\build-hotupdate.ps1` | 打印 `热更新包 ... 完成` |
| 能连服务器 | `ssh root@139.224.169.126 "docker ps"` | 能看到 `dicetycoon` 容器 |

出热更新包时如果报“没有安装包版本 x 的 AOT 快照”，先 `git pull`。快照在 `Client/HotUpdateBase/` 里，打整包的人要把它提交进 git（见 §3.4）。

---

## 2. 先判断改了什么

| 改动位置 | 类型 | 去看 |
|---|---|---|
| `Client/Assets/Scripts/**`（界面、表现、网络客户端） | 客户端 | §3.1 |
| `Client/Assets/GameRes/**`、Prefab（Tools/Build UI）、音效 | 客户端 | §3.1 |
| `Tables/Datas/*.xlsx`（只改数值） | 配表 | §3.2 |
| `Shared/**`（规则、效果、协议、事件、ClientGame）、`Tables/Defines/*.xml` | Shared | §3.2 |
| `Server/**` | 服务器 | §3.3 |
| `Client/Assets/Launcher/**`、`Client/Packages/manifest.json`、NuGet 包、Player Settings、Unity 版本、原生插件 | AOT | §3.4 |

拿不准的时候，直接按 §3.1 出热更新包：它会自动检查兼容性，不能热更新时会报错，告诉你去打整包。

**要不要把协议版本 +1**（`Shared/Protocol/ProtocolInfo.cs` 的 `Version`）：改了客户端也会用到的 Shared 内容时要加，包括消息、事件字段、`ClientGame`、配表**结构**。只调配表数值、只改服务器内部逻辑，都不用加。加了以后，没更新的客户端会被服务器拒绝登录，提示重启更新。

---

## 3. 各类改动的完整步骤

### 3.1 只改客户端
1. 改代码。可以开 Unity 在编辑器里点 Play 试，从 `Launch` 场景或直接从 Lobby 场景运行都行。
2. 改了界面布局（`UIBuilder`），执行 Unity 菜单 **Tools/Build UI**；加了图片，执行 ArtSync。
3. **关闭 Unity**，出热更新包并发布：
   ```bat
   powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1 -Publish
   ```
   不想关 Unity：先在编辑器里执行菜单 **Tools/HotUpdate/Build Hot Update (Android)**，再运行 `tools\publish-hotupdate.ps1 -Cloud`。
4. 提交代码。
5. 玩家下次打开游戏时自动下载。已经在游戏里的玩家要重启才会更新。

### 3.2 改了 Shared 或配表
1. 改代码。规则改动先写测试（CLAUDE.md 规则 5）；改配表后运行 `Tables\gen.bat`。
2. 测试：
   ```bat
   dotnet test
   powershell -ExecutionPolicy Bypass -File tools\regression.ps1
   ```
3. 按 §2 判断要不要把 `ProtocolInfo.Version` +1。
4. 打开 Unity 执行 **Tools/Rebuild Config Bundle**（改了配表才需要；出热更新包时也会自动做），然后关闭 Unity。
5. 出热更新包并发布，**紧接着**部署服务器：
   ```bat
   powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1 -Publish
   powershell -ExecutionPolicy Bypass -File tools\deploy-server.ps1
   ```
   两步之间登录的玩家可能遇到版本不一致，重启游戏就好。部署服务器会中断正在进行的对局，尽量挑没人玩的时候。
6. 提交代码。

### 3.3 只改服务器
```bat
powershell -ExecutionPolicy Bypass -File tools\regression.ps1
powershell -ExecutionPolicy Bypass -File tools\deploy-server.ps1
```
最后提交代码。改了数据库表结构：现在还没有迁移，要先备份再删库（[Deploy.md](Deploy.md)「运维」）。

### 3.4 AOT 改动：打整包
1. Unity → Project Settings → Player，把 **Version**（bundleVersion）提高，比如 `1.0` → `1.1`。
2. 关闭 Unity，打整包（大约 10 分钟）：
   ```bat
   "D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe" -batchmode -quit -projectPath Client -buildTarget Android -executeMethod BuildScript.BuildAndroidDev -logFile build.log
   ```
   产物：
   - APK：`Client/Builds/Android/DiceTycoon-dev-<版本>.apk`
   - AOT 快照：`Client/HotUpdateBase/Android/<版本>/`
3. **把快照提交进 git**。以后在任何电脑上出这个版本的热更新包都要用它：
   ```bat
   git add Client/HotUpdateBase Client/Assets/Resources/LauncherConfig.asset
   git commit -m "整包 <版本>：AOT 快照"
   ```
4. 发布这个版本的热更新目录（整包时已经生成了资源包）：
   ```bat
   powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1 -Cloud
   ```
   不发布的话，新 APK 检查更新会失败，只能离线进入。
5. 如果服务器也改了，部署服务器。
6. 把 APK 发给玩家安装。旧 APK 仍然只能拿到旧版本目录下的热更新；要是协议版本也变了，旧 APK 会被拒绝登录，提示安装新包。

> 旧版本的快照（`HotUpdateBase/Android/<旧版本>/`）在还有玩家用旧 APK 时先别删。

---

## 4. 验证

| 想确认 | 做法 |
|---|---|
| 服务器在运行 | 浏览器打开 `http://139.224.169.126:5294/`，会显示地图数、在线人数、房间数 |
| 热更新已发布 | 浏览器打开 `http://139.224.169.126:5294/hotupdate/Android/1.0/DefaultPackage/DefaultPackage.version`，显示刚发布的资源版本 |
| 对局正常 | `dotnet artifacts\bin\BotClient\debug\BotClient.dll --server ws://139.224.169.126:5294/ws --count 3 --games 1 --no-verify`，结果显示“通过” |
| 手机上已更新 | 打开游戏时出现“下载更新”进度条（没有改动的文件不会重新下载） |

默认服务器地址（`HotUpdateInfo.DefaultServerUrl`）：真机连云服务器 `ws://139.224.169.126:5294/ws`，Unity 编辑器里连本机 `127.0.0.1`（配合 `run-server.bat`）。
手机想连别的服务器：在大厅设置里改，或者在启动时“检查更新失败”的弹窗里改。改过的地址会记住。
**换了云服务器 IP**：要改 `Client/Assets/Launcher/HotUpdateInfo.cs`，然后按 §3.4 提高 bundleVersion 打整包（启动器是 AOT）。已经装了旧包的玩家，要在设置里手动改地址。

---

## 5. 出问题怎么办

| 现象 | 原因和处理 |
|---|---|
| `build-hotupdate.ps1` 提示 Unity 编辑器正开着 | 关闭 Unity，或者改用编辑器菜单出包 |
| 提示“没有安装包版本 x 的 AOT 快照” | 先 `git pull`；还是没有，说明这个版本没打过整包或没提交快照，按 §3.4 打整包 |
| 提示“用到了安装包里没有的类型或函数” | 这次改动不能热更新，按 §3.4 打整包 |
| 提示“HybridCLR 还没安装” | 按 §1.3 安装 |
| `deploy-server.ps1` 测试失败 | 修好再部署；确实要先部署时加 `-SkipTests` |
| 部署时提示 30 秒内没有启动 | 脚本会打印容器日志；修好后重新部署，或者按 [Deploy.md](Deploy.md) 回滚 |
| ssh 要求输密码，或者 `Permission denied` | 这台电脑还没做 §1.4 |
| 手机提示“版本和服务器不一致” | 重启游戏完成更新；还不行就是热更新没发布，或者服务器没部署，按 §3.2 第 5 步补上 |
| 手机一直“检查更新失败” | 确认服务器地址填对了；在浏览器打开 §4 的版本文件地址试试；确认阿里云防火墙放行了 5294 |
| 进度条显示“正在加载…”时闪退 | 热更新 DLL 和安装包的 development 选项不一致（1.2 之前的包有这个问题），或者热更新代码有原生崩溃。装最新整包；还不行就用无线调试抓 logcat |
| 真机报 `MissingMethodException` / `ExecutionEngineException` | 热更新代码用到了安装包里没有的 AOT 代码，兼容性检查没拦住。提高 bundleVersion 打整包 |
| 想撤回一次热更新 | `git checkout` 回上一个提交，重新出热更新包并发布（资源版本号会变新，客户端照常下载） |

---

## 6. 哪些东西在 git 里，哪些不在

| 内容 | 在 git 里 | 说明 |
|---|---|---|
| 代码、配表、文档、部署脚本、Dockerfile | ✅ | |
| `Client/HotUpdateBase/<平台>/<版本>/`（AOT 快照） | ✅ | 打整包后**必须提交** |
| `Client/Assets/Resources/LauncherConfig.asset` | ✅ | 整包时写入内置资源版本 |
| HybridCLR、YooAsset 的配置（`ProjectSettings/HybridCLRSettings.asset`、`Assets/AssetBundleCollectorSetting.asset`） | ✅ | 由 Tools/HotUpdate/Setup 生成 |
| `tools/deploy.local.json` | ❌ | 每台电脑自己建（§1.4） |
| `Client/Library/`（含 HybridCLR 安装） | ❌ | Unity 自动生成；HybridCLR 要重新安装（§1.3） |
| `Client/Bundles/`（资源包输出）、`Client/Builds/`（APK） | ❌ | 随时可以重新生成 |
| `Server/hotupdate/`、`Server/*.db` | ❌ | 本机调试用 |
| 云服务器上的 `/srv/dicetycoon/data`（玩家数据） | ❌ | 定期备份（[Deploy.md](Deploy.md)） |
